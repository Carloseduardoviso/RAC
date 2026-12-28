using RAC.Application;
using static RAC.Application.RacTaskQualityCostSummary;

public sealed class RacTaskQualityCostSummaryTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid B = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid C = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    [Fact]
    public void CompleteReviewsAndMeasuredCostProduceScopedMetrics()
    {
        var result = Summarize([A, B, C], [new(A, true), new(B, false), new(C, true)],
            [new(A, 100, false), new(B, 200, false), new(C, 300, false)]);
        Assert.Equal(3, result.TaskCount);
        Assert.Equal(3, result.ReviewedCount);
        Assert.Equal(2, result.AcceptedCount);
        Assert.Equal(2m / 3m * 100m, result.AcceptancePercent);
        Assert.Equal(600L, result.KnownMeasuredCostCents);
        Assert.Equal(300m, result.CostPerAcceptedTaskCents);
        Assert.True(result.CompleteCoverage);
        Assert.False(result.IndependentEvidenceVerified);
    }

    [Fact]
    public void MissingEvidenceIsUnknownAndNeverZero()
    {
        var result = Summarize([A, B], [], []);
        Assert.Equal(0, result.ReviewedCount);
        Assert.Null(result.AcceptancePercent);
        Assert.Null(result.KnownMeasuredCostCents);
        Assert.Null(result.KnownEstimatedCostCents);
        Assert.Null(result.CostPerAcceptedTaskCents);
        Assert.False(result.CompleteCoverage);
    }

    [Fact]
    public void IncompleteReviewsOrEstimatedCostsCannotProduceFullCohortEfficiency()
    {
        var result = Summarize([A, B], [new(A, true)],
            [new(A, 100, false), new(B, 500, true)]);
        Assert.Equal(1, result.ReviewedCount);
        Assert.Equal(100m, result.AcceptancePercent);
        Assert.Equal(100L, result.KnownMeasuredCostCents);
        Assert.Equal(500L, result.KnownEstimatedCostCents);
        Assert.Equal(1, result.MeasuredCostCount);
        Assert.Equal(1, result.EstimatedCostCount);
        Assert.Null(result.CostPerAcceptedTaskCents);
        Assert.False(result.CompleteCoverage);
    }

    [Fact]
    public void ValidZeroCostIsNotUnknown()
    {
        var result = Summarize([A], [new(A, true)], [new(A, 0, false)]);
        Assert.Equal(0L, result.KnownMeasuredCostCents);
        Assert.Equal(0m, result.CostPerAcceptedTaskCents);
        Assert.True(result.CompleteCoverage);
    }

    [Fact]
    public void NoAcceptedTasksHasNoCostPerAcceptedTask()
    {
        var result = Summarize([A], [new(A, false)], [new(A, 42, false)]);
        Assert.Equal(0m, result.AcceptancePercent);
        Assert.Null(result.CostPerAcceptedTaskCents);
        Assert.True(result.CompleteCoverage);
    }

    [Fact]
    public void RejectsDuplicateOrForeignTaskEvidence()
    {
        Assert.Throws<ArgumentException>(() => Summarize([A, A], [], []));
        Assert.Throws<ArgumentException>(() => Summarize([A], [new(A, true), new(A, false)], []));
        Assert.Throws<ArgumentException>(() => Summarize([A], [], [new(A, 10, false), new(A, 20, true)]));
        Assert.Throws<ArgumentException>(() => Summarize([A], [new(B, true)], []));
        Assert.Throws<ArgumentException>(() => Summarize([A], [], [new(B, 10, false)]));
    }

    [Fact]
    public void RejectsInvalidAndUnreasonablyLargeValues()
    {
        Assert.Throws<ArgumentException>(() => Summarize([], [], []));
        Assert.Throws<ArgumentException>(() => Summarize([Guid.Empty], [], []));
        Assert.Throws<ArgumentException>(() => Summarize([A], [], [new(A, -1, false)]));
        Assert.Throws<ArgumentException>(() => Summarize([A], [], [new(A, long.MaxValue, false)]));
    }
}
