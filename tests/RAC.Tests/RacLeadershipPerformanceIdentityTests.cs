using RAC.Application;
using Xunit;

public sealed class RacLeadershipPerformanceIdentityTests
{
    [Theory]
    [InlineData(" virtual-leader","evidence-1")]
    [InlineData("virtual-leader","evidence-1 ")]
    public void RejectsAmbiguousEvidenceIdentity(string member,string evidence)
    {
        var day = new DateOnly(2026,12,19);
        var observation = new RacLeadershipPerformance.Observation(member,evidence,day,day,90,10,10,9,10,20,1,true);
        Assert.Throws<ArgumentException>(()=>RacLeadershipPerformance.Evaluate(observation,day,false));
    }
}
