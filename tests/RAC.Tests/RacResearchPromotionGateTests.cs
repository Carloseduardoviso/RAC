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

    [Theory]
    [InlineData("V1")]
    [InlineData("V2")]
    public void Recognized_version_does_not_allow_forged_window_dates(string version)
    {
        var fake=new IndependentResearchWindow(version,new DateOnly(2025,1,1));
        var result=RacResearchPromotionGate.Evaluate(null,fake,
            new DateTimeOffset(2026,12,22,0,0,0,TimeSpan.Zero),true,true);
        Assert.Contains("PROSPECTIVE_WINDOW_UNKNOWN",result.Reasons);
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

    [Theory]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, true)]
    public void Forecast_abstention_is_required_in_promotion_review(bool calibration,
        bool evidenceVerified, bool riskApproved, bool eligible)
    {
        var now = new DateTimeOffset(2027, 7, 1, 0, 0, 0, TimeSpan.Zero);
        var study = new RacShadowSixMonthValidation.Result(true,
            "SIX_MONTH_WALK_FORWARD_RISK_SHADOW_ONLY",
            RacShadowSixMonthValidation.RequiredMonths, [], 1, 180, 0, 60,
            0, 0, 1, 1, false, false, false, [],
            [new("BTCUSDT", 6, 0, 0, 6, 60, 0, 0.01m, 0.01m, 1m,
                "REVIEW_REQUIRED_NOT_APPROVED", true)], "Synthetic test only");
        var rows = Enumerable.Range(0, 40).Select(i =>
            new ResearchForecastCalibration.Observation(now.AddDays(-50+i),
                now.AddDays(-49+i), i%2==0 ? 0.9m : 0.1m, i%2==0, true, true)).ToArray();
        var result = RacResearchPromotionGate.Evaluate(study, IndependentResearchWindow.V2,
            now, true, true, calibration ? rows : null, 0.5m, evidenceVerified, riskApproved);
        Assert.Equal(eligible, result.ResearchReviewEligible);
        Assert.False(result.TradingAuthorized);
        Assert.Equal(eligible ? "RESEARCH_REVIEW_ONLY" : "RESEARCH_BLOCKED", result.Status);
        if (!calibration) Assert.Contains("CALIBRATION_NOT_ELIGIBLE", result.Reasons);
        if (!evidenceVerified) Assert.Contains("INDEPENDENT_EVIDENCE_REQUIRED", result.Reasons);
        if (!riskApproved) Assert.Contains("INDEPENDENT_RISK_REVIEW_REQUIRED", result.Reasons);

        var legacy = RacResearchPromotionGate.Evaluate(study, IndependentResearchWindow.V2,
            now, true, true);
        Assert.False(legacy.ResearchReviewEligible);
        Assert.Contains("INVALID_PREDECLARED_BASELINE", legacy.Reasons);
    }

    // The six-month loader derives all these counters from the rows. Mutating
    // its DTO cannot suppress an already established no-unresolved-exits gate.
    [Theory]
    [InlineData("row-unresolved")]
    [InlineData("negative-aggregate")]
    [InlineData("eligible-count")]
    [InlineData("unresolved-agent-count")]
    public void Contradictory_historical_counts_cannot_grant_research_review(string fault)
    {
        var now = new DateTimeOffset(2027, 7, 1, 0, 0, 0, TimeSpan.Zero);
        var study = new RacShadowSixMonthValidation.Result(true,
            "SIX_MONTH_WALK_FORWARD_RISK_SHADOW_ONLY",
            RacShadowSixMonthValidation.RequiredMonths, [], 1, 180, 0, 60,
            0, 0, 1, 1, false, false, false, [],
            [new("BTCUSDT", 6, 0, 0, 6, 60, 0, 0.01m, 0.01m, 1m,
                "REVIEW_REQUIRED_NOT_APPROVED", true)], "Synthetic test only");
        study = fault switch
        {
            "row-unresolved" => study with { Rows=[study.Rows[0] with { UnresolvedExits=1 }] },
            "negative-aggregate" => study with { UnresolvedExits=-1 },
            "eligible-count" => study with { AgentsEligibleForResearchReview=2 },
            "unresolved-agent-count" => study with { AgentsWithUnresolvedExits=1 },
            _ => throw new ArgumentException("Invalid test fault.")
        };
        var rows = Enumerable.Range(0, 40).Select(i =>
            new ResearchForecastCalibration.Observation(now.AddDays(-50+i),
                now.AddDays(-49+i), i%2==0 ? 0.9m : 0.1m, i%2==0, true, true)).ToArray();

        var result=RacResearchPromotionGate.Evaluate(study,IndependentResearchWindow.V2,
            now,true,true,rows,0.5m,true,true);
        Assert.Equal("RESEARCH_BLOCKED",result.Status);
        Assert.Contains("HISTORICAL_DATA_INCONSISTENT",result.Reasons);
        if(fault=="row-unresolved") Assert.Contains("UNRESOLVED_EXITS",result.Reasons);
        Assert.False(result.ResearchReviewEligible);
        Assert.False(result.TradingAuthorized);
    }
}
