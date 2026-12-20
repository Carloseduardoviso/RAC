using RAC.Application;
using Xunit;
public sealed class RacOrganizationDrainPolicyTests
{
    [Theory]
    [InlineData(null,0,"EVIDENCE_REQUIRED",false)]
    [InlineData(0,null,"EVIDENCE_REQUIRED",false)]
    [InlineData(0,1,"OPEN_POSITIONS",false)]
    [InlineData(1,0,"DRAIN_REQUIRED",false)]
    [InlineData(0,0,"DEACTIVATION_REVIEW",true)]
    public void RequiresCompleteDrainEvidence(int? tasks,int? positions,string state,bool eligible)
    {
        var result=RacOrganizationDrainPolicy.Evaluate("virtual-agent",false,tasks,positions);
        Assert.Equal(state,result.State);
        Assert.Equal(eligible,result.EligibleForReview);
        Assert.False(result.TradingAuthorized);
    }
    [Theory]
    [InlineData("ana")]
    [InlineData("carlos")]
    [InlineData("rebeca")]
    public void ProtectsFoundingLeaders(string id)
        => Assert.False(RacOrganizationDrainPolicy.Evaluate(id,false,0,0).EligibleForReview);
}
