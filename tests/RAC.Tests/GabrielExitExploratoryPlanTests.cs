using RAC.Application;
using Xunit;
namespace RAC.Tests;
public class GabrielExitExploratoryPlanTests
{
    [Fact]
    public void ExitHypothesesPreserveCostsExposureAndLegacyPlan()
    {
        var legacy=ResearchExperimentPlan.Build(new[]{"BTCUSDT"});
        var plan=GabrielExitExploratoryPlan.Build(new[]{"BTCUSDT"});
        Assert.Equal(24,plan.Count);
        Assert.Equal(24,plan.Distinct().Count());
        Assert.All(legacy,x=>{Assert.Equal(2m,x.Parameters.StopPct);Assert.Equal(4m,x.Parameters.TargetPct);});
        Assert.All(plan,x=>{
            Assert.Contains(x.Parameters.StopPct,new[]{1m,1.5m});
            Assert.Equal(x.Parameters.StopPct*2,x.Parameters.TargetPct);
            Assert.Contains(x with {Parameters=x.Parameters with {StopPct=2m,TargetPct=4m}},legacy);
            Assert.False(x.Parameters.TradingAuthorized);
            Assert.Throws<ArgumentException>(()=>ResearchExperimentIdentity.Create(x));
        });
    }
}
