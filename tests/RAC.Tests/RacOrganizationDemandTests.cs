using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationDemandTests
{
    [Fact]
    public void DeduplicatesWorkloadsAndUsesExistingCapacity()
    {
        var gaps = RacOrganizationDemand.Detect(
            [new("AUDIT", null, 7, 3), new("AUDIT", null, 2, 3)],
            [new("miguel", "AUDIT", "REGISTERED", null),
             new("virtual-audit", "AUDIT", "PENDING_HOMOLOGATION", null)]);
        var gap = Assert.Single(gaps);
        Assert.Equal(9, gap.PendingTasks);
        Assert.Equal(3, gap.AvailableCapacity);
        Assert.Equal(1, gap.MissingAgents); Assert.Equal(1, gap.PendingAgents);
    }

    [Fact]
    public void TradingAssetsAreSeparatedAndNoDemandMeansNoProvisioning()
    {
        var gaps = RacOrganizationDemand.Detect(
            [new("PAPER_TRADING", "btc", 3, 2), new("PAPER_TRADING", "ETH", 1, 2)],
            [new("market-btc", "PAPER_TRADING", "REGISTERED", "BTC")]);
        Assert.Equal(2, gaps.Count);
        Assert.Equal("BTC", gaps[0].Asset);
        Assert.Equal(1, gaps[0].MissingAgents);
        Assert.Equal("ETH", gaps[1].Asset);
        Assert.Equal(1, gaps[1].MissingAgents);
        Assert.Empty(RacOrganizationDemand.Detect(
            [new("AUDIT", null, 0, 1)], []));
    }

    [Fact]
    public void RejectsInvalidCapacityAndUnsupportedRoles()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RacOrganizationDemand.Detect(
            [new("AUDIT", null, 3, 0)], []));
        Assert.Throws<ArgumentException>(() => RacOrganizationDemand.Detect(
            [new("RISK", null, 3, 2)], []));
        Assert.Throws<ArgumentException>(() => RacOrganizationDemand.Detect(
            [new("PAPER_TRADING", "../BTC", 3, 2)], []));
    }

    [Fact]
    public void LargeCombinedDemandDoesNotOverflow()
    {
        var gaps = RacOrganizationDemand.Detect(
            [new("AUDIT", null, int.MaxValue, 1), new("AUDIT", null, int.MaxValue, 1)], []);
        Assert.Equal(2L * int.MaxValue, Assert.Single(gaps).MissingAgents);
    }

    [Fact]
    public void RepeatedReportAndMemberAreCountedOnce()
    {
        var report = new RacOrganizationDemand.Workload("AUDIT", null, 7, 3, "report-1");
        var member = new RacOrganizationDemand.Member("miguel", "AUDIT", "REGISTERED", null);
        var gap = Assert.Single(RacOrganizationDemand.Detect([report, report], [member, member]));
        Assert.Equal(7, gap.PendingTasks);
        Assert.Equal(3, gap.AvailableCapacity);
        Assert.Equal(2, gap.MissingAgents);
    }

    [Fact]
    public void PendingProposalSuppressesAdditionalHiring()
    {
        Assert.Empty(RacOrganizationDemand.Detect([new("AUDIT", null, 2, 3)],
            [new("virtual-audit", "AUDIT", "PENDING_HOMOLOGATION", null)]));
    }

    [Fact]
    public void ConflictingIdentitiesAreRejected()
    {
        Assert.Throws<ArgumentException>(() => RacOrganizationDemand.Detect(
            [new("AUDIT", null, 2, 3, "r1"), new("AUDIT", null, 3, 3, "r1")], []));
        Assert.Throws<ArgumentException>(() => RacOrganizationDemand.Detect(
            [new("AUDIT", null, 2, 3)],
            [new("miguel", "AUDIT", "REGISTERED", null), new("miguel", "AUDIT", "PENDING_HOMOLOGATION", null)]));
    }
}
