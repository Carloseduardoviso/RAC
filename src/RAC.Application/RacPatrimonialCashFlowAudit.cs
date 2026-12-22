using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Read-only reconciliation of declared synthetic historical cash movements.
/// It is not a cash account, custody assertion, financial advice, budget or transfer interface.
/// </summary>
public static class RacPatrimonialCashFlowAudit
{
    private const int MaxAccounts = 1000;
    private const int MaxStatements = 10000;
    private const int MaxMovements = 10000;
    private const long MaxMinorUnits = 1_000_000_000_000;

    public enum MovementKind
    {
        Contribution = 1, Withdrawal = 2, Dividend = 3, OtherIncome = 4, Expense = 5,
        Fee = 6, TransferOut = 7, TransferIn = 8
    }

    public sealed record Account(string OwnerId, string InstitutionId, string AccountId, string Currency);

    public sealed record AuditRequest(string OwnerId, DateTimeOffset StartUtc, DateTimeOffset EndUtc,
        DateTimeOffset EvaluatedUtc, IReadOnlyList<Account> ExpectedAccounts);

    public sealed record AccountStatement(Account Account, string EvidenceId, string SourceEvidenceSha256,
        DateTimeOffset PeriodStartUtc, DateTimeOffset PeriodEndUtc, DateTimeOffset AvailableUtc,
        long? OpeningMinorUnits, long? ClosingMinorUnits, int? ExpectedMovementCount);

    public sealed record Movement(Account Account, string EvidenceId, string SourceLineId,
        string SourceEvidenceSha256, DateTimeOffset BookedUtc, DateTimeOffset AvailableUtc,
        MovementKind Kind, long AmountMinorUnits, string? TransferId);

    public sealed record AccountRow(Account Account, long? StatementOpeningMinorUnits, long? StatementClosingMinorUnits,
        long? ExpectedClosingMinorUnits, long? DifferenceMinorUnits, int? ExpectedMovementCount,
        int KnownMovementCount, IReadOnlyList<string> EvidenceIds, IReadOnlyList<string> Findings)
    {
        public bool Reconciled => Findings.Count == 0;
    }

    public sealed record CurrencyRow(string Currency, long OpeningMinorUnits, long ClosingMinorUnits,
        long ContributionsMinorUnits, long WithdrawalsMinorUnits, long DividendsMinorUnits, long OtherIncomeMinorUnits,
        long ExpensesMinorUnits, long FeesMinorUnits, long NetExternalMinorUnits, long InternalTransferredMinorUnits);

    public sealed record Report(string OwnerId, DateTimeOffset StartUtc, DateTimeOffset EndUtc, DateTimeOffset EvaluatedUtc,
        IReadOnlyList<AccountRow> Accounts, IReadOnlyList<CurrencyRow> Currencies,
        IReadOnlyList<string> Findings, string EvidenceSha256)
    {
        public bool Reconciled => Accounts.Count > 0 && Accounts.All(x => x.Reconciled) && Findings.Count == 0;
        public string Status => Reconciled ? "RECONCILED_DECLARED_CASH_FLOW" : "RECONCILIATION_REQUIRED";
        public bool TradingAuthorized => false;
        public bool TransferAuthorized => false;
        public bool SpendingAuthorized => false;
        public bool CustodyVerified => false;
    }

    public static Report Evaluate(AuditRequest request, IReadOnlyList<AccountStatement> statements,
        IReadOnlyList<Movement> movements)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(statements);
        ArgumentNullException.ThrowIfNull(movements);
        var start = request.StartUtc.ToUniversalTime();
        var end = request.EndUtc.ToUniversalTime();
        var evaluated = request.EvaluatedUtc.ToUniversalTime();
        if (!RacTreasuryPlanning.ValidId(request.OwnerId) || start == default ||
            start >= end || evaluated < end || end - start > TimeSpan.FromDays(366) ||
            request.ExpectedAccounts is null || request.ExpectedAccounts.Count is < 1 or > MaxAccounts ||
            statements.Count > MaxStatements || movements.Count > MaxMovements)
            throw new ArgumentException("Invalid historical cash audit scope.");

        var scope = new HashSet<Account>();
        foreach (var account in request.ExpectedAccounts)
            if (!ValidAccount(account, request.OwnerId) || !scope.Add(account))
                throw new ArgumentException("Invalid or duplicate expected cash account.");

        // Validate membership for every input, including unavailable records, before reading
        // their values. Never expose or combine another holder's or account's evidence.
        if (statements.Any(x => x is null || !ValidAccount(x.Account, request.OwnerId) || !scope.Contains(x.Account)) ||
            movements.Any(x => x is null || !ValidAccount(x.Account, request.OwnerId) || !scope.Contains(x.Account)))
            throw new ArgumentException("Evidence is outside the declared account scope.");

        var knownStatements = statements.Where(x => x.AvailableUtc <= evaluated).Select(x => x with
        {
            PeriodStartUtc = x.PeriodStartUtc.ToUniversalTime(),
            PeriodEndUtc = x.PeriodEndUtc.ToUniversalTime(),
            AvailableUtc = x.AvailableUtc.ToUniversalTime()
        }).Distinct().ToArray();

        var knownMovements = movements.Where(x => x.AvailableUtc <= evaluated).Select(x => x with
        {
            BookedUtc = x.BookedUtc.ToUniversalTime(),
            AvailableUtc = x.AvailableUtc.ToUniversalTime()
        }).Distinct().ToArray();

        foreach (var statement in knownStatements)
            if (!ValidEvidence(statement.EvidenceId, statement.SourceEvidenceSha256) ||
                statement.PeriodStartUtc != start || statement.PeriodEndUtc != end || statement.AvailableUtc < end ||
                statement.OpeningMinorUnits is < 0 or > MaxMinorUnits ||
                statement.ClosingMinorUnits is < 0 or > MaxMinorUnits ||
                statement.ExpectedMovementCount is < 0 or > MaxMovements)
                throw new ArgumentException("Malformed declared cash statement.");

        foreach (var movement in knownMovements)
            if (!ValidEvidence(movement.EvidenceId, movement.SourceEvidenceSha256) ||
                !RacTreasuryPlanning.ValidId(movement.SourceLineId) ||
                !Enum.IsDefined(movement.Kind) || movement.AmountMinorUnits is <= 0 or > MaxMinorUnits ||
                movement.BookedUtc < start || movement.BookedUtc >= end || movement.AvailableUtc < movement.BookedUtc ||
                (IsTransfer(movement.Kind) ? !RacTreasuryPlanning.ValidId(movement.TransferId) : movement.TransferId is not null))
                throw new ArgumentException("Malformed declared cash movement.");

        var findings = new SortedSet<string>(StringComparer.Ordinal);
        var conflictingIds = knownStatements.Select(x => x.EvidenceId).Concat(knownMovements.Select(x => x.EvidenceId))
            .GroupBy(x => x, StringComparer.Ordinal).Where(x => x.Count() > 1)
            .Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        if (conflictingIds.Count != 0) findings.Add("CONFLICTING_EVIDENCE_ID");

        var conflictingLines = knownMovements.GroupBy(x => (x.Account, x.SourceLineId)).Where(x => x.Count() > 1)
            .Select(x => x.Key).ToHashSet();
        if (conflictingLines.Count != 0) findings.Add("CONFLICTING_SOURCE_LINE");

        bool Ambiguous(Movement movement) =>
            conflictingIds.Contains(movement.EvidenceId) || conflictingLines.Contains((movement.Account, movement.SourceLineId));

        // Internal transfer pairs are eliminated only if exactly one matched debit and
        // credit are known, same native currency, same amount, distinct scoped accounts.
        foreach (var group in knownMovements.Where(x => IsTransfer(x.Kind) && !Ambiguous(x))
                     .GroupBy(x => x.TransferId!, StringComparer.Ordinal))
        {
            var outs = group.Where(x => x.Kind == MovementKind.TransferOut).ToArray();
            var ins = group.Where(x => x.Kind == MovementKind.TransferIn).ToArray();
            if (outs.Length != 1 || ins.Length != 1)
            {
                findings.Add("TRANSFER_LEGS_MISSING_OR_AMBIGUOUS:" + group.Key);
                continue;
            }
            var debit = outs[0];
            var credit = ins[0];
            if (debit.Account == credit.Account || debit.Account.Currency != credit.Account.Currency)
                findings.Add("TRANSFER_SCOPE_MISMATCH:" + group.Key);
            if (debit.AmountMinorUnits != credit.AmountMinorUnits)
                findings.Add("TRANSFER_AMOUNT_MISMATCH:" + group.Key);
            if (debit.BookedUtc > credit.BookedUtc)
                findings.Add("TRANSFER_CHRONOLOGY_INVALID:" + group.Key);
        }

        var statementLookup = knownStatements.ToLookup(x => x.Account);
        var movementLookup = knownMovements.ToLookup(x => x.Account);
        var accounts = new List<AccountRow>();
        foreach (var account in scope.OrderBy(x => x.Currency, StringComparer.Ordinal)
                     .ThenBy(x => x.InstitutionId, StringComparer.Ordinal).ThenBy(x => x.AccountId, StringComparer.Ordinal))
        {
            var accountFindings = new SortedSet<string>(StringComparer.Ordinal);
            var accountStatements = statementLookup[account].ToArray();
            var accountMovements = movementLookup[account].ToArray();
            var statement = accountStatements.Length == 1 && !conflictingIds.Contains(accountStatements[0].EvidenceId)
                ? accountStatements[0] : null;
            if (accountStatements.Length == 0)
                accountFindings.Add("MISSING_STATEMENT");
            else if (statement is null)
                accountFindings.Add("CONFLICTING_STATEMENT");
            if (accountMovements.Any(Ambiguous))
                accountFindings.Add("AMBIGUOUS_MOVEMENTS");
            if (statement is not null &&
                (statement.OpeningMinorUnits is null || statement.ClosingMinorUnits is null ||
                 statement.ExpectedMovementCount is null))
                accountFindings.Add("INCOMPLETE_STATEMENT");
            if (statement?.ExpectedMovementCount is { } expectedCount && expectedCount != accountMovements.Length)
                accountFindings.Add("MOVEMENT_COUNT_MISMATCH");

            long? expectedClosing = null;
            long? difference = null;
            if (accountFindings.Count == 0 && statement is not null)
            {
                long running = statement.OpeningMinorUnits!.Value;
                // Equal timestamps carry no trustworthy relative ordering. Compute the
                // balance at each declared booking instant, without inventing intratimestamp time.
                foreach (var booking in accountMovements.GroupBy(x => x.BookedUtc).OrderBy(x => x.Key))
                {
                    running += booking.Sum(SignedAmount);
                    if (running < 0)
                        accountFindings.Add("NEGATIVE_INTERMEDIATE_BALANCE");
                }
                expectedClosing = running;
                difference = expectedClosing - statement.ClosingMinorUnits!.Value;
                if (difference != 0)
                    accountFindings.Add("CLOSING_BALANCE_MISMATCH");
            }

            if (accountFindings.Count != 0)
                findings.Add("ACCOUNT_RECONCILIATION_REQUIRED:" + account.InstitutionId + ":" + account.AccountId + ":" + account.Currency);
            accounts.Add(new(account, statement?.OpeningMinorUnits, statement?.ClosingMinorUnits, expectedClosing,
                difference, statement?.ExpectedMovementCount, accountMovements.Length,
                Array.AsReadOnly(accountStatements.Select(x => x.EvidenceId)
                    .Concat(accountMovements.Select(x => x.EvidenceId)).Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal).ToArray()),
                Array.AsReadOnly(accountFindings.ToArray())));
        }

        var currencies = new List<CurrencyRow>();
        // Suppress all consolidated values if any expected account or transfer fails.
        // This includes a matching closing balance but missing net-zero movement evidence.
        if (findings.Count == 0)
        {
            var byCurrency = knownMovements.ToLookup(x => x.Account.Currency, StringComparer.Ordinal);
            foreach (var group in accounts.GroupBy(x => x.Account.Currency))
            {
                var currencyMovements = byCurrency[group.Key];
                long Total(MovementKind kind) => currencyMovements.Where(x => x.Kind == kind).Sum(x => x.AmountMinorUnits);
                var opening = group.Sum(x => x.StatementOpeningMinorUnits!.Value);
                var closing = group.Sum(x => x.StatementClosingMinorUnits!.Value);
                var contributions = Total(MovementKind.Contribution);
                var withdrawals = Total(MovementKind.Withdrawal);
                var dividends = Total(MovementKind.Dividend);
                var otherIncome = Total(MovementKind.OtherIncome);
                var expenses = Total(MovementKind.Expense);
                var fees = Total(MovementKind.Fee);
                var transfer = Total(MovementKind.TransferOut);
                var net = contributions - withdrawals + dividends + otherIncome - expenses - fees;
                if (closing - opening != net || transfer != Total(MovementKind.TransferIn))
                    throw new InvalidOperationException("Declared cash consolidation did not reconcile.");
                currencies.Add(new(group.Key, opening, closing, contributions, withdrawals, dividends,
                    otherIncome, expenses, fees, net, transfer));
            }
        }

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_PATRIMONIAL_CASH_FLOW_AUDIT_V1",
            request.OwnerId,
            StartUtc = start,
            EndUtc = end,
            EvaluatedUtc = evaluated,
            ExpectedAccounts = scope.Select(x => JsonSerializer.Serialize(x)).Order(StringComparer.Ordinal).ToArray(),
            KnownStatements = knownStatements.Select(x => JsonSerializer.Serialize(x)).Order(StringComparer.Ordinal).ToArray(),
            KnownMovements = knownMovements.Select(x => JsonSerializer.Serialize(x)).Order(StringComparer.Ordinal).ToArray()
        })));

        return new(request.OwnerId, start, end, evaluated, Array.AsReadOnly(accounts.ToArray()),
            Array.AsReadOnly(currencies.ToArray()), Array.AsReadOnly(findings.ToArray()), digest);
    }

    private static bool IsTransfer(MovementKind kind) => kind is MovementKind.TransferOut or MovementKind.TransferIn;

    private static long SignedAmount(Movement movement) => movement.Kind switch
    {
        MovementKind.Contribution or MovementKind.Dividend or MovementKind.OtherIncome or MovementKind.TransferIn =>
            movement.AmountMinorUnits,
        _ => -movement.AmountMinorUnits
    };

    private static bool ValidAccount(Account? account, string owner) =>
        account is not null && account.OwnerId == owner &&
        RacTreasuryPlanning.ValidId(account.InstitutionId) && RacTreasuryPlanning.ValidId(account.AccountId) &&
        account.Currency is "BRL" or "USD" or "EUR";

    private static bool ValidEvidence(string? id, string? digest) => RacTreasuryPlanning.ValidId(id) &&
        digest is { Length: 64 } && digest.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
}
