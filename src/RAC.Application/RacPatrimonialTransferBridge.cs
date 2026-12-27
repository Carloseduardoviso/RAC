using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacPatrimonialCashFlowAudit;

namespace RAC.Application;

/// <summary>
/// Retrospective, synthetic transfer-in-transit bridge over a fixed month
/// partition (14.17/18). This models only complete declared transfer pairs,
/// not account statements, cash available, income, custody, or execution.
/// It does not relax the existing monthly or period cash reconciliation.
/// </summary>
public static class RacPatrimonialTransferBridge
{
    private const int MaxAccounts = 64;
    private const int MaxMovements = 10000;
    private const long MaxMinorUnits = 1_000_000_000_000;

    public sealed record Pair(string TransferId, Account DebitAccount, Account CreditAccount,
        string Currency, long AmountMinorUnits, DateTimeOffset DebitBookedUtc,
        DateTimeOffset CreditBookedUtc, string DebitEvidenceId, string CreditEvidenceId);
    public sealed record MonthRow(DateTimeOffset StartUtc, DateTimeOffset EndUtc, string Currency,
        long OpeningTransitMinorUnits, long SentMinorUnits, long ReceivedMinorUnits,
        long ClosingTransitMinorUnits);
    public sealed record Report(string Reason, DateTimeOffset StartUtc, DateTimeOffset EndUtc,
        DateTimeOffset EvaluatedUtc, IReadOnlyList<Pair> Pairs, IReadOnlyList<MonthRow> Months,
        string? EvidenceSha256)
    {
        public bool PairsMatched => Reason == "MATCHED_DECLARED_TRANSFER_PAIRS";
        public bool CashReconciled => false;
        public bool CustodyVerified => false;
        public bool RealBalancesVerified => false;
        public bool TransferAuthorized => false;
        public bool TradingAuthorized => false;
        public bool SpendingAuthorized => false;
    }

    public static Report Evaluate(RacPatrimonialPeriodContinuity.Request request,
        IReadOnlyList<Movement> movements)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(movements);
        var start = request.StartUtc.ToUniversalTime();
        var evaluated = request.EvaluatedUtc.ToUniversalTime();
        if (request.Mode != RacPatrimonialSimulation.SyntheticMode ||
            !RacTreasuryPlanning.ValidId(request.OwnerId) || start == default || start.Year >= 9999 ||
            start.Day != 1 || start.TimeOfDay != TimeSpan.Zero || request.Months is < 2 or > 12 ||
            request.ExpectedAccounts is null || request.ExpectedAccounts.Count is < 1 or > MaxAccounts ||
            movements.Count > MaxMovements)
            throw new ArgumentException("Invalid synthetic transfer bridge scope.");
        var end = start.AddMonths(request.Months);
        if (evaluated < end)
            throw new ArgumentException("Invalid synthetic transfer bridge scope.");

        var scope = new HashSet<Account>();
        foreach (var account in request.ExpectedAccounts)
            if (account is null || account.OwnerId != request.OwnerId ||
                !RacTreasuryPlanning.ValidId(account.InstitutionId) ||
                !RacTreasuryPlanning.ValidId(account.AccountId) ||
                account.Currency is not ("BRL" or "USD" or "EUR") || !scope.Add(account))
                throw new ArgumentException("Invalid or duplicate expected transfer account.");
        // Validate account membership even for unavailable rows, before exposing
        // any amount or report. Unknown-at-cutoff payload otherwise has no effect.
        if (movements.Any(x => x is null || !scope.Contains(x.Account)))
            throw new ArgumentException("Evidence is outside the declared transfer scope.");

        Report Block(string reason) => new(reason, start, end, evaluated,
            Array.Empty<Pair>(), Array.Empty<MonthRow>(), null);
        var known = movements.Where(x => x.AvailableUtc <= evaluated).Select(x => x with
        {
            BookedUtc = x.BookedUtc.ToUniversalTime(),
            AvailableUtc = x.AvailableUtc.ToUniversalTime()
        }).Distinct().ToArray();
        if (known.Length == 0)
            return Block("NO_TRANSFER_DECLARATIONS");
        foreach (var leg in known)
            if (leg.Kind is not (MovementKind.TransferOut or MovementKind.TransferIn) ||
                !RacTreasuryPlanning.ValidId(leg.TransferId) || !RacTreasuryPlanning.ValidId(leg.EvidenceId) ||
                !RacTreasuryPlanning.ValidId(leg.SourceLineId) || !ValidDigest(leg.SourceEvidenceSha256) ||
                leg.AmountMinorUnits is <= 0 or > MaxMinorUnits ||
                leg.BookedUtc < start || leg.BookedUtc >= end || leg.AvailableUtc < leg.BookedUtc)
                return Block("INVALID_TRANSFER_LEG");

        if (known.GroupBy(x => x.EvidenceId, StringComparer.Ordinal).Any(x => x.Count() != 1))
            return Block("CONFLICTING_EVIDENCE_ID");
        if (known.GroupBy(x => (x.Account, x.SourceLineId)).Any(x => x.Count() != 1))
            return Block("CONFLICTING_SOURCE_LINE");

        var pairs = new List<Pair>();
        foreach (var group in known.GroupBy(x => x.TransferId!, StringComparer.Ordinal)
            .OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var outs = group.Where(x => x.Kind == MovementKind.TransferOut).ToArray();
            var ins = group.Where(x => x.Kind == MovementKind.TransferIn).ToArray();
            // A bridge accepts neither open-ended transfers nor a synthetic
            // counterpart. Every leg must match independently within this window.
            if (outs.Length != 1 || ins.Length != 1)
                return Block("TRANSFER_LEGS_MISSING_OR_AMBIGUOUS");
            var debit = outs[0];
            var credit = ins[0];
            if (debit.Account == credit.Account || debit.Account.Currency != credit.Account.Currency)
                return Block("TRANSFER_SCOPE_MISMATCH");
            if (debit.AmountMinorUnits != credit.AmountMinorUnits)
                return Block("TRANSFER_AMOUNT_MISMATCH");
            if (debit.BookedUtc > credit.BookedUtc)
                return Block("TRANSFER_CHRONOLOGY_INVALID");
            pairs.Add(new(group.Key, debit.Account, credit.Account, debit.Account.Currency,
                debit.AmountMinorUnits, debit.BookedUtc, credit.BookedUtc,
                debit.EvidenceId, credit.EvidenceId));
        }

        // A separate stock for complete declared pairs, retrospectively known at
        // EvaluatedUtc. Never add it to a statement cash balance or income.
        // Bookings exactly at a boundary belong to the next half-open month.
        var currencies = scope.Select(x => x.Currency).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToArray();
        var openings = currencies.ToDictionary(x => x, _ => 0L, StringComparer.Ordinal);
        var pairsByCurrency = pairs.ToLookup(x => x.Currency, StringComparer.Ordinal);
        var months = new List<MonthRow>();
        for (var n = 0; n < request.Months; n++)
        {
            var month = start.AddMonths(n);
            var monthEnd = month.AddMonths(1);
            foreach (var currency in currencies)
            {
                var sent = pairsByCurrency[currency].Where(x => x.DebitBookedUtc >= month &&
                    x.DebitBookedUtc < monthEnd).Sum(x => x.AmountMinorUnits);
                var received = pairsByCurrency[currency].Where(x => x.CreditBookedUtc >= month &&
                    x.CreditBookedUtc < monthEnd).Sum(x => x.AmountMinorUnits);
                var opening = openings[currency];
                // 10,000 inputs * at most 10^12 minor units is below Int64.
                var closing = opening + sent - received;
                if (closing < 0)
                    return Block("TRANSFER_STOCK_MISMATCH");
                months.Add(new(month, monthEnd, currency, opening, sent, received, closing));
                openings[currency] = closing;
            }
        }
        if (openings.Values.Any(x => x != 0))
            return Block("TRANSFER_STOCK_MISMATCH");

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_PATRIMONIAL_TRANSFER_BRIDGE_V1", request.Mode, request.OwnerId,
            StartUtc = start, EndUtc = end, EvaluatedUtc = evaluated,
            ExpectedAccounts = scope.OrderBy(x => x.Currency, StringComparer.Ordinal)
                .ThenBy(x => x.InstitutionId, StringComparer.Ordinal).ThenBy(x => x.AccountId, StringComparer.Ordinal),
            KnownLegs = known.OrderBy(x => x.EvidenceId, StringComparer.Ordinal)
        })));
        return new("MATCHED_DECLARED_TRANSFER_PAIRS", start, end, evaluated,
            pairs.AsReadOnly(), months.AsReadOnly(), digest);
    }

    private static bool ValidDigest(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F') && value.Any(c => c != '0');
}
