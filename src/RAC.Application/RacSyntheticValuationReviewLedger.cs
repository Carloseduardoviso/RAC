namespace RAC.Application;

/// <summary>Offline documentary history and descriptive report for fictional valuation examples.
/// No securities, price feed, recommendation, schedule, execution or operational authority.</summary>
public static class RacSyntheticValuationReviewLedger
{
    public enum ReviewReason { Periodic = 1, Event = 2 }
    public sealed record Declaration(string Id, int Revision, DateTimeOffset At, ReviewReason Reason,
        string EvidenceId, IReadOnlyList<decimal> Flows, IReadOnlyList<decimal> Rates,
        decimal? Reference, bool AssumptionsReviewed, bool UncertaintyReviewed);
    public sealed record Row(string Id, int Revision, DateTimeOffset At, ReviewReason Reason,
        string EvidenceId, decimal? Reference, bool AssumptionsReviewed, bool UncertaintyReviewed,
        decimal? MinimumIllustrativeValue, decimal? MaximumIllustrativeValue, string Comparison);
    public sealed record Report(IReadOnlyList<Row> History, IReadOnlyList<Row> Latest, int IncompleteCount)
    {
        public bool RecommendationProvided => false;
        public bool TradingAuthorized => false;
        public bool SourceAuthenticated => false;
    }

    public static Report Build(IReadOnlyList<Declaration> declarations)
    {
        ArgumentNullException.ThrowIfNull(declarations);
        if (declarations.Count > 1000) throw new ArgumentException("Too many fictional reviews.");
        var rows = declarations.ToArray();
        if (rows.Length > 1000 || rows.Any(x => x is null || !Synthetic(x.Id) || !Synthetic(x.EvidenceId) ||
            x.Revision < 1 || x.At == default || !Enum.IsDefined(x.Reason) ||
            x.Reference is < 0m or > 30_000_000_000_000m) ||
            rows.Select(x => x.EvidenceId).Distinct(StringComparer.Ordinal).Count() != rows.Length)
            throw new ArgumentException("Invalid fictional review evidence.");
        var history = new List<Row>(rows.Length);
        foreach (var group in rows.GroupBy(x => x.Id).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var ordered = group.OrderBy(x => x.Revision).ToArray();
            for (int i = 0; i < ordered.Length; i++)
            {
                var x = ordered[i];
                if (x.Revision != i + 1 || (i > 0 && x.At <= ordered[i - 1].At))
                    throw new ArgumentException("Fictional review chronology is incomplete or repeated.");
                var illustrative = RacSyntheticDiscountedCashFlow.Evaluate(x.Id, x.Flows, x.Rates);
                bool reviewed = x.AssumptionsReviewed && x.UncertaintyReviewed;
                var comparison = !reviewed ? "INCOMPLETE_DECLARATIONS" :
                    x.Reference is null ? "REFERENCE_NOT_DECLARED" :
                    x.Reference < illustrative.MinimumIllustrativeValue ? "BELOW_ILLUSTRATIVE_RANGE" :
                    x.Reference > illustrative.MaximumIllustrativeValue ? "ABOVE_ILLUSTRATIVE_RANGE" :
                    "WITHIN_ILLUSTRATIVE_RANGE";
                history.Add(new(x.Id, x.Revision, x.At.ToUniversalTime(), x.Reason, x.EvidenceId,
                    x.Reference, x.AssumptionsReviewed, x.UncertaintyReviewed,
                    reviewed ? illustrative.MinimumIllustrativeValue : null,
                    reviewed ? illustrative.MaximumIllustrativeValue : null, comparison));
            }
        }
        var latest = history.GroupBy(x => x.Id).Select(g => g.Last()).ToArray();
        return new(Array.AsReadOnly(history.ToArray()), Array.AsReadOnly(latest),
            latest.Count(x => x.Comparison is "INCOMPLETE_DECLARATIONS" or "REFERENCE_NOT_DECLARED"));
    }

    private static bool Synthetic(string? value) => value is { Length: > 6 and <= 64 } &&
        value.StartsWith("SYNTH_", StringComparison.Ordinal) && value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
}