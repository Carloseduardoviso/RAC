using RAC.Application;
using Xunit;

public sealed class RacOrganizationSuccessionPolicyTests
{
    [Theory]
    [InlineData("ana")]
    [InlineData("rebeca")]
    [InlineData("carlos")]
    public void ProtectsFounders(string id)
        => Assert.False(RacOrganizationSuccessionPolicy.Evaluate(id,"virtual-successor",false,0,0,true,true).EligibleForReview);

    [Fact]
    public void RequiresDrainAndContinuityEvidence()
    {
        Assert.False(RacOrganizationSuccessionPolicy.Evaluate("virtual-old","virtual-new",false,1,0,true,true).EligibleForReview);
        Assert.False(RacOrganizationSuccessionPolicy.Evaluate("virtual-old","virtual-new",false,0,0,false,true).EligibleForReview);
        var result = RacOrganizationSuccessionPolicy.Evaluate("virtual-old","virtual-new",false,0,0,true,true);
        Assert.True(result.EligibleForReview);
        Assert.False(result.TradingAuthorized);
    }
}
