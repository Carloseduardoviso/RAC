using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Synthetic nominal opportunity-cost comparison over a common horizon and
/// declared settled cash. No fiscal calculation, forecast, ranking or execution.
/// </summary>
public static class RacScenarioOpportunityCost
{
    public sealed record Request(string Id, string Currency, decimal Principal, int HorizonDays);
    public sealed record Assumption(string Id, bool IsCash, string Currency, decimal HorizonGrossReturn,
        decimal EntryCost, decimal ExitCost, decimal HoldingCost, decimal? AssumedTax);
    public sealed record Scenario(string Id, bool IsCash, decimal GrossClosing, decimal TotalDeclaredCost,
        decimal AssumedTax, decimal NetClosing, decimal NetChange, decimal DifferenceFromCash);

    public sealed record Result(string Status, string Currency, decimal Principal, int HorizonDays,
        decimal? BenchmarkClosing, IReadOnlyList<Scenario> Scenarios, string TreasuryEvidenceSha256,
        string EvidenceSha256)
    {
        public bool TradingAuthorized => false;
        public bool TransferAuthorized => false;
        public bool RiskChangeAuthorized => false;
        public bool RecommendationProvided => false;
        public bool TaxDetermined => false;
        public bool ReturnGuaranteed => false;
        public bool IndependentEvidenceAuthenticated => false;
    }

    public static Result Compare(Request request, RacTreasuryAccount account,
        IReadOnlyList<RacTreasuryCommitment> commitments, IReadOnlyList<Assumption> assumptions,
        DateTimeOffset asOf, TimeSpan maxAge)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(assumptions);
        if (!RacTreasuryPlanning.ValidId(request.Id) || !RacTreasuryPlanning.ValidCurrency(request.Currency) ||
            account.Currency != request.Currency || !RacTreasuryPlanning.ValidAmount(request.Principal) ||
            request.Principal == 0m || request.HorizonDays is < 1 or > 3650 ||
            assumptions.Count is < 2 or > 12)
            throw new ArgumentException("Invalid synthetic comparison boundary.");

        var ordered = assumptions.ToArray();
        if (ordered.Any(x => x is null || !RacTreasuryPlanning.ValidId(x.Id) ||
            x.Currency != request.Currency || x.HorizonGrossReturn is < -1m or > 10m ||
            !RacTreasuryPlanning.ValidAmount(x.EntryCost) || !RacTreasuryPlanning.ValidAmount(x.ExitCost) ||
            !RacTreasuryPlanning.ValidAmount(x.HoldingCost) || x.AssumedTax is not { } tax ||
            !RacTreasuryPlanning.ValidAmount(tax) || (x.IsCash && (x.EntryCost != 0m || x.ExitCost != 0m))) ||
            ordered.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != ordered.Length ||
            ordered.Count(x => x.IsCash) != 1 || !ordered.Any(x => !x.IsCash && x.HorizonGrossReturn < 0m))
            throw new ArgumentException("Explicit comparable cash and stress assumptions are required.");

        ordered = ordered.OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();
        // Reuse account reconciliation, freshness, reserved and committed cash.
        // This is declared evidence only, not a financial balance assertion.
        var treasury = RacTreasuryPlanning.Evaluate([account], commitments, asOf, maxAge);
        var evidence = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_OPPORTUNITY_COST_V1", Treasury = treasury.EvidenceSha256,
            request.Id, request.Currency, Principal = Canonical(request.Principal), request.HorizonDays,
            Assumptions = ordered.Select(x => new
            {
                x.Id, x.IsCash, x.Currency, Return = Canonical(x.HorizonGrossReturn),
                Entry = Canonical(x.EntryCost), Exit = Canonical(x.ExitCost), Holding = Canonical(x.HoldingCost),
                AssumedTax = Canonical(x.AssumedTax!.Value)
            })
        })));
        Result Block(string status) => new(status, request.Currency, request.Principal, request.HorizonDays,
            null, Array.AsReadOnly(Array.Empty<Scenario>()), treasury.EvidenceSha256, evidence);
        if (treasury.Status != "PLANNING_ONLY" || treasury.Accounts.Count != 1)
            return Block("TREASURY_RECONCILIATION_REQUIRED");
        if (request.Principal > treasury.Accounts.Single().PlanningHeadroom)
            return Block("INSUFFICIENT_DECLARED_HEADROOM");

        var raw = new List<Scenario>(ordered.Length);
        foreach (var x in ordered)
        {
            // All quantities use the same declared currency and whole horizon.
            // No annualization, external funds, fractional leverage or implied tax rates.
            if (x.EntryCost > request.Principal)
                return Block("INFEASIBLE_WITHOUT_EXTERNAL_FUNDS");
            var gross = (request.Principal - x.EntryCost) * (1m + x.HorizonGrossReturn);
            var tax = x.AssumedTax!.Value;
            var net = gross - x.ExitCost - x.HoldingCost - tax;
            if (net < 0m)
                return Block("INFEASIBLE_WITHOUT_EXTERNAL_FUNDS");
            raw.Add(new(x.Id, x.IsCash, gross, x.EntryCost + x.ExitCost + x.HoldingCost,
                tax, net, net - request.Principal, 0m));
        }
        var benchmark = raw.Single(x => x.IsCash).NetClosing;
        var scenarios = raw.Select(x => x with { DifferenceFromCash = x.NetClosing - benchmark }).ToArray();
        return new("SYNTHETIC_COMPARISON_ONLY", request.Currency, request.Principal, request.HorizonDays,
            benchmark, Array.AsReadOnly(scenarios), treasury.EvidenceSha256, evidence);
    }

    private static string Canonical(decimal amount) => amount.ToString("G29", CultureInfo.InvariantCulture);
}
