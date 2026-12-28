namespace RAC.Application;

/// <summary>
/// Read-only summary of declared task-level quality reviews and cost observations.
/// Missing data remains unknown. It does not verify evidence independently or
/// authorize decisions, promotions, spending, or trading.
/// </summary>
public static class RacTaskQualityCostSummary
{
    private const int MaxTasks = 10_000;
    private const long MaxCostCents = 1_000_000_000_000L;
    public sealed record QualityReview(Guid TaskId, bool Accepted);
    public sealed record CostObservation(Guid TaskId, long AmountCents, bool Estimated);

    public sealed record Report(int TaskCount, int ReviewedCount, int AcceptedCount,
        decimal? AcceptancePercent, int MeasuredCostCount, int EstimatedCostCount,
        long? KnownMeasuredCostCents, long? KnownEstimatedCostCents,
        decimal? CostPerAcceptedTaskCents, bool CompleteCoverage)
    {
        public string Currency => "BRL";
        public bool IndependentEvidenceVerified => false;
        public bool PromotionAuthorized => false;
        public bool BudgetChangeAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public static Report Summarize(IReadOnlyList<Guid> taskIds,
        IReadOnlyList<QualityReview> reviews, IReadOnlyList<CostObservation> costs)
    {
        ArgumentNullException.ThrowIfNull(taskIds);
        ArgumentNullException.ThrowIfNull(reviews);
        ArgumentNullException.ThrowIfNull(costs);
        if (taskIds.Count is < 1 or > MaxTasks || reviews.Count > MaxTasks || costs.Count > MaxTasks)
            throw new ArgumentException("Invalid reporting scope.");

        var tasks = taskIds.Take(MaxTasks + 1).ToArray();
        var reviewSnapshot = reviews.Take(MaxTasks + 1).ToArray();
        var costSnapshot = costs.Take(MaxTasks + 1).ToArray();
        if (tasks.Length != taskIds.Count || tasks.Length is < 1 or > MaxTasks ||
            reviewSnapshot.Length != reviews.Count || reviewSnapshot.Length > tasks.Length ||
            costSnapshot.Length != costs.Count || costSnapshot.Length > tasks.Length)
            throw new ArgumentException("Invalid reporting scope.");

        var cohort = new HashSet<Guid>();
        foreach (var id in tasks)
            if (id == Guid.Empty || !cohort.Add(id))
                throw new ArgumentException("Invalid or duplicate task.", nameof(taskIds));

        var reviewed = new HashSet<Guid>();
        var accepted = 0;
        foreach (var review in reviewSnapshot)
        {
            if (review is null || !cohort.Contains(review.TaskId) || !reviewed.Add(review.TaskId))
                throw new ArgumentException("Invalid or duplicate quality review.", nameof(reviews));
            if (review.Accepted) accepted++;
        }

        var costed = new HashSet<Guid>();
        var measuredCount = 0;
        var estimatedCount = 0;
        long measured = 0, estimated = 0;
        foreach (var cost in costSnapshot)
        {
            if (cost is null || !cohort.Contains(cost.TaskId) || !costed.Add(cost.TaskId) ||
                cost.AmountCents is < 0 or > MaxCostCents)
                throw new ArgumentException("Invalid or duplicate cost observation.", nameof(costs));

            if (cost.Estimated)
            {
                estimatedCount++;
                estimated += cost.AmountCents;
            }
            else
            {
                measuredCount++;
                measured += cost.AmountCents;
            }
        }

        bool complete = reviewed.Count == tasks.Length && measuredCount == tasks.Length;
        return new Report(tasks.Length, reviewed.Count, accepted,
            reviewed.Count == 0 ? null : (decimal)accepted / reviewed.Count * 100m,
            measuredCount, estimatedCount, measuredCount == 0 ? null : measured,
            estimatedCount == 0 ? null : estimated,
            complete && accepted > 0 ? (decimal)measured / accepted : null, complete);
    }
}
