using RAC.Application;
using Xunit;
namespace RAC.Tests;
public class GabrielExploratoryPlanV2Tests
{
    [Fact]
    public void ExploratoryPlanPreservesLegacyAndCannotUseLegacyIdentity()
    {
        var legacy=ResearchExperimentPlan.Build(new[]{"BTCUSDT"});
        var plan=GabrielExploratoryPlanV2.Build(new[]{"BTCUSDT"});
        Assert.Equal(24,legacy.Count);
        Assert.Equal(24,plan.Count);
        Assert.Equal(24,plan.Distinct().Count());
        Assert.All(plan,row=>{Assert.Contains(row.Parameters.CandleMinutes,new[]{15,30});Assert.False(row.Parameters.TradingAuthorized);Assert.Equal("RESEARCH_ONLY",row.Parameters.Status);Assert.Throws<ArgumentException>(()=>ResearchExperimentIdentity.Create(row));Assert.Equal(0m,ResearchExperimentReplay.Run(Enumerable.Repeat(new ResearchExperimentReplay.Minute(100,100,100000),3000).ToArray(),row.Parameters).NetPct);});
    }
}
