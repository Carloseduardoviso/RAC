using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationDemandConservativeTests
{
    [Fact]
    public void ConflictingCapacityEstimatesUseLowerCapacity()
    {
        var gap = Assert.Single(RacOrganizationDemand.Detect(
            [new("AUDIT", null, 4, 5, "a"), new("AUDIT", null, 4, 2, "b")],
            [new("miguel", "AUDIT", "REGISTERED", null)]));
        Assert.Equal(8, gap.PendingTasks);
        Assert.Equal(2, gap.AvailableCapacity);
        Assert.Equal(3, gap.MissingAgents);
    }

    [Fact]
    public void UnavailableMembersDoNotCountAsCapacity()
    {
        var gap = Assert.Single(RacOrganizationDemand.Detect(
            [new("AUDIT", null, 4, 2)],
            [new("virtual-a", "AUDIT", "DISABLED", null)]));
        Assert.Equal(0, gap.AvailableCapacity);
        Assert.Equal(2, gap.MissingAgents);
    }
}
