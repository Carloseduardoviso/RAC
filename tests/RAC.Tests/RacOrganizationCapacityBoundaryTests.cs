using RAC.Application;
using Xunit;
public sealed class RacOrganizationCapacityBoundaryTests
{
    [Theory]
    [InlineData(5,0,4)]
    [InlineData(2,3,3)]
    [InlineData(1,2,2)]
    public void ExistingAndPendingAgentsCannotExceedCapacity(int active,int pending,int missing)
    {
        var now=DateTimeOffset.UtcNow;
        var limits=new RacOrganizationCapacityPolicy.Limits(100,5,TimeSpan.FromHours(1),2);
        var snapshot=new RacOrganizationCapacityPolicy.Snapshot(0,10,active,pending,missing,2,null);
        var result=RacOrganizationCapacityPolicy.Evaluate(limits,snapshot,now,100);
        Assert.Equal(0,result.CandidateCount);
        Assert.False(result.TradingAuthorized);
    }
}
