using RAC.Application;
using Xunit;
namespace RAC.Tests;
public class PaperRecoveryPlanTests
{
    [Theory]
    [InlineData(false,false,"REVIEW_POSITION_WITHOUT_EXIT")]
    [InlineData(false,true,"KEEP_LOCKED_RISK_LIMIT")]
    [InlineData(true,false,"REVIEW_SIMULATED_EXIT")]
    [InlineData(true,true,"REVIEW_SIMULATED_EXIT")]
    public void RecommendationIsAdvisory(bool stop,bool risk,string expected)
    {
        Assert.Equal(expected,PaperRecoveryPlan.Recommend(new(100,99,stop,risk?"LIMIT":null)));
    }
    [Fact]
    public void MissingEvidenceRequiresRefresh()
        => Assert.Equal("REFRESH_EVIDENCE",PaperRecoveryPlan.Recommend(null));
}
