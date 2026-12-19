using RAC.Application;
namespace RAC.Tests;
public sealed class RacOrganizationHiringMalformedTests
{
    [Theory]
    [InlineData("RISK")]
    [InlineData("ARBITRARY_CODE")]
    public void InvalidCompetencyFailsClosed(string role)
    {
        var r=Assert.Single(RacOrganizationHiringPolicy.Plan(
            new[]{new RacOrganizationDemand.Gap("AUDIT",null,2,1,1)},Guid.NewGuid(),1));
        var decision=RacOrganizationHiringReview.Evaluate(
            r with {Proposal=r.Proposal with {Role=role}},null,null);
        Assert.False(decision.EligibleForRegistration);
        Assert.False(decision.TradingAuthorized);
        Assert.Equal("INVALID_RECOMMENDATION",decision.Reason);
    }
}
