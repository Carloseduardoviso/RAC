using RAC.Application;

namespace RAC.Tests;

public sealed class RacResearchPromotionGateTests
{
    [Fact]
    public void Missing_study_and_evidence_fail_closed()
    {
        var result=RacResearchPromotionGate.Evaluate(null,null,
            new DateTimeOffset(2027,8,1,0,0,0,TimeSpan.Zero),false,false);
        Assert.Equal("RESEARCH_BLOCKED",result.Status);
        Assert.Contains("HISTORICAL_STUDY_UNAVAILABLE",result.Reasons);
        Assert.Contains("PROSPECTIVE_WINDOW_UNKNOWN",result.Reasons);
        Assert.Contains("PROSPECTIVE_EVIDENCE_NOT_VERIFIED",result.Reasons);
        Assert.False(result.ResearchReviewEligible);
        Assert.False(result.TradingAuthorized);
    }

    [Theory]
    [InlineData(2026,12,19)]
    [InlineData(2027,6,30)]
    public void Incomplete_prospective_window_cannot_grant_review(
        int year,int month,int day)
    {
        var result=RacResearchPromotionGate.Evaluate(null,
            IndependentResearchWindow.V2,
            new DateTimeOffset(year,month,day,0,0,0,TimeSpan.Zero),
            true,true);
        Assert.Contains("PROSPECTIVE_WINDOW_INCOMPLETE",result.Reasons);
        Assert.False(result.ResearchReviewEligible);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Missing_historical_study_still_blocks_after_window_closes()
    {
        var result=RacResearchPromotionGate.Evaluate(null,
            IndependentResearchWindow.V2,
            new DateTimeOffset(2027,7,1,0,0,0,TimeSpan.Zero),
            true,true);
        Assert.DoesNotContain("PROSPECTIVE_WINDOW_INCOMPLETE",result.Reasons);
        Assert.Contains("HISTORICAL_STUDY_UNAVAILABLE",result.Reasons);
        Assert.False(result.TradingAuthorized);
    }
}
