using RAC.Application;
using Xunit;

namespace RAC.Tests;
public class PaperRecoveryRiskAssessmentTests
{
    [Theory]
    [InlineData(100, false, false)]
    [InlineData(95, true, true)]
    public void AssessesCurrentRisk(int quote, bool stop, bool risk)
    {
        var now = DateTimeOffset.UtcNow;
        var result = PaperRecoveryRiskAssessment.Assess(80, 0.2m, 96, quote, 1, 100, 100, now, now);
        Assert.Equal(stop, result.StopBreached);
        Assert.Equal(risk, result.RiskReason is not null);
    }

    [Fact]
    public void RejectsStaleQuote()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Throws<InvalidOperationException>(() =>
            PaperRecoveryRiskAssessment.Assess(80, 0.2m, 96, 100, 1, 100, 100, now.AddSeconds(-31), now));
    }
    [Theory]
    [InlineData(-1)]
    [InlineData(31)]
    public void RejectsFutureOrExpiredEvidence(int age)
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Throws<InvalidOperationException>(() =>
            PaperRecoveryRiskAssessment.Assess(80, 0.2m, 96, 100, 1, 100, 100, now.AddSeconds(-age), now));
    }

    [Fact]
    public void StopBoundaryDoesNotGrantRecoveryAuthorization()
    {
        var now = DateTimeOffset.UtcNow;
        var result = PaperRecoveryRiskAssessment.Assess(80, 0.2m, 96, 96, 1, 100, 100, now, now);
        Assert.True(result.StopBreached);
        Assert.Equal(99.2m, result.EquityBrl);
        Assert.Null(result.RiskReason);
    }

    [Theory]
    [InlineData(0,100)]
    [InlineData(100,0)]
    public void RejectsInvalidRiskReferences(int dayStart, int peak)
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Throws<InvalidOperationException>(() =>
            PaperRecoveryRiskAssessment.Assess(80, 0.2m, 96, 100, 1, dayStart, peak, now, now));
    }
}
