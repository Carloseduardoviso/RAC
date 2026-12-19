using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationScopeRegressionTests
{
    [Fact]
    public void DemandRejectsAssetOnNonTradingWorkloadOrRelevantMember()
    {
        Assert.Throws<ArgumentException>(() => RacOrganizationDemand.Detect([new("AUDIT", "BTC", 2, 1)], []));
        Assert.Throws<ArgumentException>(() => RacOrganizationDemand.Detect([new("AUDIT", null, 2, 1)], [new("audit", "AUDIT", "REGISTERED", "BTC")]));
        Assert.Throws<ArgumentException>(() => RacOrganizationDemand.Detect([new("AUDIT", null, 2, 1)], [new("audit", "AUDIT", "PENDING_HOMOLOGATION", "BTC")]));
    }

    [Fact]
    public void PendingAgentsOnlyReduceDemandForTheirOwnAsset()
    {
        var gap = Assert.Single(RacOrganizationDemand.Detect([new("PAPER_TRADING", "ETH", 2, 1)], [
            new("pending-btc", "PAPER_TRADING", "PENDING_HOMOLOGATION", "BTC"),
            new("pending-eth", "PAPER_TRADING", "PENDING_HOMOLOGATION", "ETH")]));
        Assert.Equal("ETH", gap.Asset);
        Assert.Equal(1L, gap.PendingAgents);
        Assert.Equal(1L, gap.MissingAgents);
    }

    [Fact]
    public void IndependentReviewsCannotShareTheSameReviewIdentifier()
    {
        var proposal = Assert.Single(RacOrganizationHiringPolicy.Plan([new("AUDIT", null, 2, 1, 1)], Guid.NewGuid(), 1));
        var result = RacOrganizationHiringReview.Evaluate(proposal,
            new("rebeca", proposal.Proposal.Id, "review-1", true),
            new("carlos", proposal.Proposal.Id, " REVIEW-1 ", true));
        Assert.Equal("DISTINCT_REVIEW_EVIDENCE_REQUIRED", result.Reason);
        Assert.False(result.EligibleForRegistration);
        Assert.False(result.TradingAuthorized);
    }

    [Theory]
    [InlineData(85, 85, 20, 75, "PROMOTION_REVIEW")]
    [InlineData(84, 85, 20, 75, "RETAIN_REVIEW")]
    [InlineData(85, 85, 21, 75, "RETAIN_REVIEW")]
    [InlineData(100, 100, 80, 100, "DEACTIVATION_REVIEW")]
    public void LeadershipThresholdsPreserveRiskPrecedence(int competence, int quality, int risk, int cost, string expected) =>
        Assert.Equal(expected, RacLeadershipPolicy.Evaluate("virtual-leader", false, new(competence, quality, risk, cost, true)));
}
