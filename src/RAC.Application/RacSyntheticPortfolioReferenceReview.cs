namespace RAC.Application;

/// <summary>Offline comparison of user-declared fictional observations against illustrative reference values, not a policy engine.</summary>
public static class RacSyntheticPortfolioReferenceReview
{
    public enum Metric { Capital, Concentration, SectorShare, Loss, Risk, Reserve, Turnover }
    public sealed record Reference(Metric Metric, decimal Local, decimal Global, decimal? Observed);
    public sealed record Row(Metric Metric, decimal Local, decimal Global, decimal? Observed,
        decimal StricterReference, string Unit, string Status);
    public sealed record Report(string FictionalPortfolio, IReadOnlyList<Row> Rows)
    {
        public bool TradingAuthorized => false;
        public bool RiskChangeAuthorized => false;
    }

    public static Report Evaluate(string fictionalPortfolio, IReadOnlyList<Reference> references)
    {
        ArgumentNullException.ThrowIfNull(references);
        if (fictionalPortfolio is not { Length: > 6 and <= 64 } ||
            !fictionalPortfolio.StartsWith("SYNTH_", StringComparison.Ordinal) ||
            !fictionalPortfolio.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_') ||
            references.Count != Enum.GetValues<Metric>().Length)
            throw new ArgumentException("Expected a complete fictional reference set.");
        var input = references.ToArray();
        if (input.Length != Enum.GetValues<Metric>().Length ||
            input.Any(x => x is null || !Enum.IsDefined(x.Metric) ||
                !Valid(x.Metric, x.Local) || !Valid(x.Metric, x.Global) ||
                (x.Observed.HasValue && !Valid(x.Metric, x.Observed.Value))) ||
            input.Select(x => x.Metric).Distinct().Count() != input.Length)
            throw new ArgumentException("Invalid or duplicated fictional reference.");
        var rows = input.OrderBy(x => x.Metric).Select(x =>
        {
            bool minimum = x.Metric == Metric.Reserve;
            decimal reference = minimum ? Math.Max(x.Local, x.Global) : Math.Min(x.Local, x.Global);
            string status = !x.Observed.HasValue ? "NOT_OBSERVED" :
                (minimum ? x.Observed.Value < reference : x.Observed.Value > reference)
                    ? "OUTSIDE_DECLARED_REFERENCE" : "WITHIN_DECLARED_REFERENCE";
            return new Row(x.Metric, x.Local, x.Global, x.Observed, reference,
                x.Metric == Metric.Capital ? "FICTIONAL_UNIT" : "PERCENT", status);
        }).ToArray();
        return new(fictionalPortfolio, Array.AsReadOnly(rows));
    }

    private static bool Valid(Metric metric, decimal value) => value >= 0m &&
        value <= (metric == Metric.Capital ? 1_000_000_000_000m : metric == Metric.Turnover ? 100_000m : 100m);
}