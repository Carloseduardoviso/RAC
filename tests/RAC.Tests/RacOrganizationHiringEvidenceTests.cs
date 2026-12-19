using RAC.Application;
using Xunit;

public sealed class RacOrganizationHiringEvidenceTests
{
    [Fact]
    public void ApprovalCannotBeReusedForAnotherProposal()
    {
        var gap = new RacOrganizationDemand.Gap("AUDIT", null, 2, 0, 2);
        var proposals = RacOrganizationHiringPolicy.Plan([gap], Guid.NewGuid(), 2);
        Assert.Equal(2, proposals.Count);
        Assert.NotEqual(proposals[0].Proposal.Id, proposals[1].Proposal.Id);
        var first = proposals[0].Proposal.Id;
        var decision = RacOrganizationHiringReview.Evaluate(proposals[1],
            new("rebeca", first, "technical-1", true),
            new("carlos", first, "risk-1", true));
        Assert.False(decision.EligibleForRegistration);
        Assert.False(decision.TradingAuthorized);
    }
}
