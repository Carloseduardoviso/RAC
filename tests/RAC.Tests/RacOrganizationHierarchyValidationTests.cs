using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationHierarchyValidationTests
{
    private static RacOrganization.Agent Member(string id, string? supervisor) =>
        new(id, id, "CONFIGURABLE_ROLE", supervisor);

    [Fact]
    public void AcceptsInitialGraphAndLongDynamicHierarchy()
    {
        RacOrganizationHierarchy.Validate(RacOrganization.All);
        var extra = Enumerable.Range(0, 2000).Select(i => Member("custom-" + i, i == 0 ? "rebeca" : "custom-" + (i - 1)));
        RacOrganizationHierarchy.Validate(RacOrganization.All.Concat(extra.Reverse()));
    }

    [Fact]
    public void RejectsCyclesAndSelfReporting()
    {
        Assert.Throws<ArgumentException>(() => RacOrganizationHierarchy.Validate(RacOrganization.All.Concat([Member("x", "y"), Member("y", "x")])));
        Assert.Throws<ArgumentException>(() => RacOrganizationHierarchy.Validate(RacOrganization.All.Append(Member("x", "x"))));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("unknown")]
    [InlineData("ANA")]
    public void RequiresExistingCanonicalSupervisor(string? supervisor) =>
        Assert.Throws<ArgumentException>(() => RacOrganizationHierarchy.Validate(RacOrganization.All.Append(Member("x", supervisor))));

    [Fact]
    public void RejectsCaseInsensitiveDuplicatesAndInvalidIds()
    {
        Assert.Throws<ArgumentException>(() => RacOrganizationHierarchy.Validate(RacOrganization.All.Append(Member("ANA", "ana"))));
        Assert.Throws<ArgumentException>(() => RacOrganizationHierarchy.Validate(RacOrganization.All.Append(Member("invalid/id", "ana"))));
    }

    [Fact]
    public void PreservesFoundingRolesAndIndependentRiskReporting()
    {
        Assert.Throws<ArgumentException>(() => RacOrganizationHierarchy.Validate(RacOrganization.All.Where(x => x.Id != "carlos")));
        Assert.Throws<ArgumentException>(() => RacOrganizationHierarchy.Validate(RacOrganization.All.Select(x => x.Id == "carlos" ? x with { ReportsTo = "rebeca" } : x)));
        Assert.Throws<ArgumentException>(() => RacOrganizationHierarchy.Validate(RacOrganization.All.Select(x => x.Id == "rebeca" ? x with { Role = "RISK" } : x)));
    }
}
