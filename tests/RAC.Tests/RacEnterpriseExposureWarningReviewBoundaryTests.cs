using RAC.Application;

namespace RAC.Tests;

public sealed class RacEnterpriseExposureWarningReviewBoundaryTests
{
    [Fact]
    public void Only_nonempty_fictional_entity_prefix_is_accepted_at_boundary()
    {
        var now=new DateTimeOffset(2026,12,22,14,0,0,TimeSpan.Zero);
        var age=TimeSpan.FromHours(1);
        var pin=new string('A',64);

        Assert.Throws<ArgumentException>(()=>RacEnterpriseExposureWarningReview.Evaluate(
            "entity-a",now,age,pin,[],[],[]));
        Assert.Throws<ArgumentException>(()=>RacEnterpriseExposureWarningReview.Evaluate(
            "fictional-",now,age,pin,[],[],[]));

        var incomplete=RacEnterpriseExposureWarningReview.Evaluate("fictional-a",now,age,pin,[],[],[]);
        Assert.Equal("EXPOSURE_WARNING_REVIEW_BLOCKED",incomplete.Status);
        Assert.Contains("WARNING_EVIDENCE_INCOMPLETE",incomplete.Reasons);
        Assert.Empty(incomplete.Links);
        Assert.False(incomplete.NotificationAuthorized);
        Assert.False(incomplete.RiskChangeAuthorized);
        Assert.False(incomplete.TradingAuthorized);
    }
}
