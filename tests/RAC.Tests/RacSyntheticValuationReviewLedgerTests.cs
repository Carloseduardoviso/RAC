using RAC.Application;
using static RAC.Application.RacSyntheticValuationReviewLedger;
namespace RAC.Tests;
public sealed class RacSyntheticValuationReviewLedgerTests
{
    private static readonly DateTimeOffset At = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static Declaration A => new("SYNTH_A", 1, At, ReviewReason.Periodic, "SYNTH_E1",
        [110m, 121m], [.10m, 0m], 180m, true, true);
    [Fact]
    public void Shows_illustrative_range_and_declared_comparison_without_recommendation()
    {
        var report = Build([A]);
        var row = Assert.Single(report.Latest);
        Assert.Equal(200m, row.MinimumIllustrativeValue);
        Assert.Equal(231m, row.MaximumIllustrativeValue);
        Assert.Equal("BELOW_ILLUSTRATIVE_RANGE", row.Comparison);
        Assert.False(report.RecommendationProvided);
        Assert.False(report.TradingAuthorized);
    }

    [Fact]
    public void Missing_assumption_review_prevents_comparison()
    {
        var report = Build([A with { AssumptionsReviewed = false }]);
        var row = Assert.Single(report.Latest);
        Assert.Equal("INCOMPLETE_DECLARATIONS", row.Comparison);
        Assert.Null(row.MinimumIllustrativeValue);
        Assert.Equal(1, report.IncompleteCount);
    }

    [Fact]
    public void Preserves_periodic_and_event_review_chronology_and_latest_view()
    {
        var next = A with { Revision = 2, At = At.AddDays(1), Reason = ReviewReason.Event, EvidenceId = "SYNTH_E2", Reference = 210m };
        var report = Build([next, A]);
        Assert.Equal(new[] { 1, 2 }, report.History.Select(x => x.Revision));
        Assert.Equal(ReviewReason.Event, Assert.Single(report.Latest).Reason);
        Assert.Equal("WITHIN_ILLUSTRATIVE_RANGE", Assert.Single(report.Latest).Comparison);
        Assert.Equal(2, report.History.Count);
    }

    [Fact]
    public void Rejects_duplicate_revision_or_evidence_and_nonfictional_ids()
    {
        Assert.Throws<ArgumentException>(() => Build([A, A]));
        Assert.Throws<ArgumentException>(() => Build([A, A with { Revision = 2, At = At.AddDays(1) }]));
        Assert.Throws<ArgumentException>(() => Build([A with { Id = "REAL" }]));
        Assert.Throws<ArgumentException>(() => Build([A with { Revision = 2 }]));
    }

    [Fact]
    public void Above_range_and_unknown_reference_remain_descriptive()
    {
        var report = Build([A, A with { Id = "SYNTH_B", EvidenceId = "SYNTH_E2", Reference = 250m },
            A with { Id = "SYNTH_C", EvidenceId = "SYNTH_E3", Reference = null }]);
        Assert.Equal(3, report.Latest.Count);
        Assert.Equal("ABOVE_ILLUSTRATIVE_RANGE", Assert.Single(report.Latest, x => x.Id == "SYNTH_B").Comparison);
        Assert.Equal("REFERENCE_NOT_DECLARED", Assert.Single(report.Latest, x => x.Id == "SYNTH_C").Comparison);
        Assert.Equal(1, report.IncompleteCount);
    }
}