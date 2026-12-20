using RAC.Application;
using Xunit;
public sealed class RacLeadershipPerformanceBoundaryTests
{
    [Theory]
    [InlineData(-1,10,10,20)]
    [InlineData(11,10,10,20)]
    [InlineData(9,10,-1,20)]
    [InlineData(9,10,10,0)]
    public void InvalidMetricsCannotSupportPersonnelDecisions(int accepted,int reviewed,int cost,int budget)
    {
        var day=new DateOnly(2026,12,19);
        var observation=new RacLeadershipPerformance.Observation("virtual-leader","evidence",day,day,90,10,reviewed,accepted,cost,budget,1,true);
        Assert.Throws<ArgumentException>(()=>RacLeadershipPerformance.Evaluate(observation,day,false));
    }
}
