using RAC.Application;
using Xunit;

public sealed class RacOrganizationDemandEvidenceTests
{
    [Fact]
    public void ConflictingCapacityEstimatesUseConservativeCapacity()
    {
        var gap = Assert.Single(RacOrganizationDemand.Detect(
            [new("AUDIT", null, 4, 5, "r1"), new("AUDIT", null, 3, 2, "r2")],
            [new("miguel", "AUDIT", "REGISTERED", null)]));
        Assert.Equal(7L, gap.PendingTasks);
        Assert.Equal(2L, gap.AvailableCapacity);
        Assert.Equal(3L, gap.MissingAgents);
    }

    [Fact]
    public void InactiveMembersDoNotInflateCapacity()
    {
        var gap = Assert.Single(RacOrganizationDemand.Detect(
            [new("AUDIT", null, 4, 2, "r1")],
            [new("inactive", "AUDIT", "SUSPENDED", null)]));
        Assert.Equal(0L, gap.AvailableCapacity);
        Assert.Equal(2L, gap.MissingAgents);
    }
}
