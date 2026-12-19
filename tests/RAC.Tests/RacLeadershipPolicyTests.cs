using RAC.Application;
using Xunit;

public class RacLeadershipPolicyTests
{
    [Theory]
    [InlineData(90,90,10,90,true,"PROMOTION_REVIEW")]
    [InlineData(90,90,10,20,true,"DEMOTION_REVIEW")]
    [InlineData(90,90,90,90,true,"DEACTIVATION_REVIEW")]
    [InlineData(30,90,10,90,true,"REPLACEMENT_REVIEW")]
    [InlineData(90,90,10,90,false,"DEACTIVATION_REVIEW")]
    [InlineData(70,70,30,70,true,"RETAIN_REVIEW")]
    public void EvaluatesMultipleCriteria(int c,int q,int r,int cost,bool compliant,string expected)
        => Assert.Equal(expected,RacLeadershipPolicy.Evaluate("virtual-leader",false,new(c,q,r,cost,compliant)));

    [Theory]
    [InlineData("ana")]
    [InlineData("REBECA")]
    [InlineData("carlos")]
    public void ProtectsEssentialLeaders(string id)
        => Assert.Equal("ESSENTIAL_REVIEW_REQUIRED",RacLeadershipPolicy.Evaluate(id,false,new(0,0,100,0,false)));

    [Fact]
    public void RejectsInvalidScores()
        => Assert.Throws<ArgumentOutOfRangeException>(() => RacLeadershipPolicy.Evaluate("virtual-leader",false,new(101,90,10,90,true)));
}
