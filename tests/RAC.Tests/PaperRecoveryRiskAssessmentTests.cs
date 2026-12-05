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
}
