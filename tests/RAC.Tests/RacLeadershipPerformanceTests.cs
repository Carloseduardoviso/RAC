using RAC.Application;
using Xunit;

public sealed class RacLeadershipPerformanceTests
{
    private static readonly DateOnly Day = new(2026,12,19);
    private static RacLeadershipPerformance.Observation Sample() =>
        new("virtual-leader", "evidence-1", Day.AddDays(-7), Day, 90, 10, 10, 9, 10, 20, 1, true);

    [Fact]
    public void PreservesEvidenceAndComputesQualityAndCost()
    {
        var r = RacLeadershipPerformance.Evaluate(Sample(), Day, false);
        Assert.Equal(90,r.Quality);
        Assert.Equal(100,r.CostEfficiency);
        Assert.Equal("PROMOTION_REVIEW",r.Recommendation);
        Assert.Equal("evidence-1",r.EvidenceId);
        Assert.Equal(Day,r.End);
        Assert.True(r.RequiresIndependentReview);
        Assert.False(r.TradingAuthorized);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonpositiveDeclaredResultCannotSupportPromotion(int result)
        => Assert.Equal("INSUFFICIENT_RESULT_EVIDENCE",
            RacLeadershipPerformance.Evaluate(Sample() with { RiskAdjustedResult = result },Day,false).Recommendation);

    [Fact]
    public void MissingResultAndExcessCostDoNotSupportPromotion()
    {
        Assert.Equal("INSUFFICIENT_RESULT_EVIDENCE",RacLeadershipPerformance.Evaluate(Sample() with { RiskAdjustedResult = null },Day,false).Recommendation);
        var over = RacLeadershipPerformance.Evaluate(Sample() with { ActualComputeCost = 100 }, Day,false);
        Assert.Equal(20,over.CostEfficiency);
        Assert.Equal("DEMOTION_REVIEW",over.Recommendation);
    }

    [Fact]
    public void ProtectsEssentialLeaderAndRejectsInvalidEvidence()
    {
        Assert.Equal("ESSENTIAL_REVIEW_REQUIRED",RacLeadershipPerformance.Evaluate(Sample() with { MemberId = "ana" },Day,false).Recommendation);
        Assert.Throws<ArgumentException>(() => RacLeadershipPerformance.Evaluate(Sample() with { End = Day.AddDays(1) },Day,false));
        Assert.Throws<ArgumentException>(() => RacLeadershipPerformance.Evaluate(Sample() with { ReviewedDeliveries = 0 },Day,false));
    }
}
