namespace RAC.Application;

/// <summary>Educational present-value arithmetic for explicitly fictional, finite cash flows.
/// No forecast, security valuation, recommendation or transaction authority.</summary>
public static class RacSyntheticDiscountedCashFlow
{
    public sealed record Scenario(decimal DiscountRate, decimal PresentValue);
    public sealed record Report(string FictionalId, IReadOnlyList<Scenario> Scenarios,
        decimal MinimumIllustrativeValue, decimal MaximumIllustrativeValue)
    {
        public bool RealPriceEstimated => false;
        public bool TradingAuthorized => false;
        public bool RecommendationProvided => false;
    }

    public static Report Evaluate(string fictionalId, IReadOnlyList<decimal> flows, IReadOnlyList<decimal> rates)
    {
        ArgumentNullException.ThrowIfNull(flows);
        ArgumentNullException.ThrowIfNull(rates);
        if (fictionalId is not { Length: > 6 and <= 64 } ||
            !fictionalId.StartsWith("SYNTH_", StringComparison.Ordinal) ||
            !fictionalId.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_') ||
            flows.Count is < 1 or > 30 || rates.Count is < 1 or > 20)
            throw new ArgumentException("Expected finite fictional inputs.");
        var cash = flows.ToArray();
        var discount = rates.ToArray();
        if (cash.Length is < 1 or > 30 || discount.Length is < 1 or > 20 ||
            cash.Any(x => x is < 0m or > 1_000_000_000_000m) ||
            discount.Any(x => x is < 0m or > 1m) ||
            discount.Distinct().Count() != discount.Length)
            throw new ArgumentException("Invalid or repeated fictional assumptions.");
        var scenarios = discount.Order().Select(rate =>
        {
            decimal pv = 0m, factor = 1m;
            foreach (var flow in cash)
            {
                factor *= 1m + rate;
                pv += flow / factor;
            }
            return new Scenario(rate, pv);
        }).ToArray();
        return new(fictionalId, Array.AsReadOnly(scenarios),
            scenarios.Min(x => x.PresentValue), scenarios.Max(x => x.PresentValue));
    }
}