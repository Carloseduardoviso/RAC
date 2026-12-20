using RAC.Application;

namespace RAC.Tests;

public sealed class ResearchDecisionAbstentionTests
{
    [Fact]
    public void Missing_evidence_fails_closed()
    {
        var result = ResearchDecisionAbstention.Evaluate(null, 0.5m, DateTimeOffset.UtcNow, false, false);
        Assert.True(result.Abstain);
        Assert.False(result.TradingAuthorized);
        Assert.Contains("INDEPENDENT_EVIDENCE_REQUIRED", result.Reasons);
        Assert.Contains("INDEPENDENT_RISK_REVIEW_REQUIRED", result.Reasons);
        Assert.Contains("CALIBRATION_NOT_ELIGIBLE", result.Reasons);
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public void Independent_reviews_are_required(bool evidence, bool risk, bool abstain)
    {
        var now = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
        var rows = Enumerable.Range(0, 40).Select(i =>
            new ResearchForecastCalibration.Observation(now.AddDays(-50+i),
                now.AddDays(-49+i), i%2==0 ? 0.9m : 0.1m, i%2==0, true, true)).ToArray();
        var result = ResearchDecisionAbstention.Evaluate(rows, 0.5m, now, evidence, risk);
        Assert.Equal(abstain, result.Abstain);
        Assert.False(result.TradingAuthorized);
    }
}
