using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Consultative arithmetic for explicitly hypothetical outflows against one
/// declared and reconciled synthetic treasury account. No execution, source
/// authentication, recipient, recommendation, cash inflow or future return.
/// </summary>
public static class RacSyntheticWithdrawalPlanning
{
    private const int MaxAssumptions = 366;
    private const int MaxCommitments = 10000;
    private const int MaxHorizonDays = 365;

    public sealed record Request(string BrokerId, string AccountId, string Currency,
        DateOnly HorizonEndUtcDate, bool SyntheticMode);
    public sealed record Assumption(string Id, DateOnly Date, decimal Amount);
    public sealed record Day(DateOnly Date, decimal HypotheticalAmount,
        decimal CumulativeHypotheticalAmount, decimal RemainingHypotheticalHeadroom);
    public sealed record Result(string Status, string Currency, DateOnly HorizonEndUtcDate,
        decimal? DeclaredHeadroom, decimal? TotalHypotheticalAmount, decimal? RemainingHypotheticalHeadroom,
        IReadOnlyList<Day> Days, string EvidenceSha256)
    {
        public bool WithdrawalAuthorized => false;
        public bool TransferAuthorized => false;
        public bool TradingAuthorized => false;
        public bool RecommendationProvided => false;
        public bool IndependentEvidenceAuthenticated => false;
    }

    public static Result Evaluate(Request request, RacTreasuryAccount account,
        IReadOnlyList<RacTreasuryCommitment> commitments, IReadOnlyList<Assumption> assumptions,
        DateTimeOffset asOf, TimeSpan maxAge)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(commitments);
        ArgumentNullException.ThrowIfNull(assumptions);

        // Freeze the bounded declared populations before inspecting row metadata.
        var declared = Snapshot(assumptions, 1, MaxAssumptions);
        var obligations = Snapshot(commitments, 0, MaxCommitments);
        asOf = asOf.ToUniversalTime();
        var today = DateOnly.FromDateTime(asOf.UtcDateTime);
        var days = request.HorizonEndUtcDate.DayNumber - today.DayNumber;
        if (!request.SyntheticMode || !RacTreasuryPlanning.ValidId(request.BrokerId) ||
            !RacTreasuryPlanning.ValidId(request.AccountId) ||
            !RacTreasuryPlanning.ValidCurrency(request.Currency) || days is < 0 or > MaxHorizonDays ||
            request.BrokerId != account.BrokerId || request.AccountId != account.AccountId ||
            request.Currency != account.Currency)
            throw new ArgumentException("Invalid synthetic scenario boundary.");

        if (declared.Any(x => x is null || !RacTreasuryPlanning.ValidId(x.Id) ||
            x.Date < today || x.Date > request.HorizonEndUtcDate ||
            x.Amount <= 0m || !RacTreasuryPlanning.ValidAmount(x.Amount)) ||
            declared.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != declared.Length)
            throw new ArgumentException("Invalid or ambiguous synthetic assumptions.");

        var ordered = declared.OrderBy(x => x.Date).ThenBy(x => x.Id, StringComparer.Ordinal).ToArray();
        var treasury = RacTreasuryPlanning.Evaluate([account], obligations, asOf, maxAge);
        var evidence = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_WITHDRAWAL_SCENARIO_V1",
            Treasury = treasury.EvidenceSha256,
            request.BrokerId, request.AccountId, request.Currency, request.HorizonEndUtcDate,
            request.SyntheticMode,
            Assumptions = ordered.Select(x => new
            {
                x.Id, x.Date, Amount = x.Amount.ToString("G29", CultureInfo.InvariantCulture)
            })
        })));
        Result Block(string status) => new(status, request.Currency, request.HorizonEndUtcDate,
            null, null, null, Array.AsReadOnly(Array.Empty<Day>()), evidence);

        if (treasury.Status != "PLANNING_ONLY" || treasury.Accounts.Count != 1)
            return Block("TREASURY_RECONCILIATION_REQUIRED");

        var headroom = treasury.Accounts.Single().PlanningHeadroom;
        var total = ordered.Sum(x => x.Amount);
        if (total > headroom)
            return Block("INSUFFICIENT_DECLARED_HEADROOM");

        // Headroom already excludes reserves and commitments. No second
        // deduction, pooled accounts, inferred inflows or future liquidity.
        decimal cumulative = 0m;
        var daily = new List<Day>();
        foreach (var group in ordered.GroupBy(x => x.Date))
        {
            var amount = group.Sum(x => x.Amount);
            cumulative += amount;
            daily.Add(new(group.Key, amount, cumulative, headroom - cumulative));
        }
        return new("SYNTHETIC_WITHDRAWAL_SCENARIO_ONLY", request.Currency, request.HorizonEndUtcDate,
            headroom, total, headroom - total, daily.AsReadOnly(), evidence);
    }

    private static T[] Snapshot<T>(IReadOnlyList<T> source, int minimum, int maximum)
    {
        var count = source.Count;
        if (count < minimum || count > maximum)
            throw new ArgumentException("Invalid synthetic scenario dimensions.");
        var result = new T[count];
        try
        {
            for (var i = 0; i < count; i++)
                result[i] = source[i];
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ArgumentException("Synthetic evidence population changed.");
        }
        catch (IndexOutOfRangeException)
        {
            throw new ArgumentException("Synthetic evidence population changed.");
        }
        if (source.Count != count)
            throw new ArgumentException("Synthetic evidence population changed.");
        return result;
    }
}
