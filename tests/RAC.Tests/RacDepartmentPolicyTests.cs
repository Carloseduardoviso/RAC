using RAC.Application;
using Xunit;

public class RacDepartmentPolicyTests
{
    [Fact]
    public void SupportsDynamicRolesAndDeduplicates()
    {
        var d = RacDepartmentPolicy.Create("research", "Research", new[] { "NEW_ROLE", "new_role" });
        Assert.Single(d.Roles);
        Assert.True(d.Active);
    }

    [Fact]
    public void MergePreservesRolesAndRetiresEmptySource()
    {
        var a = RacDepartmentPolicy.Create("a","A",new[] {"X"});
        var b = RacDepartmentPolicy.Create("b","B",new[] {"Y"});
        var result = RacDepartmentPolicy.Merge(a,b,0);
        Assert.Equal(2,result.Target.Roles.Count);
        Assert.False(result.Source.Active);
        Assert.True(b.Active);
    }

    [Fact]
    public void RejectsOccupiedOrEssentialDepartment()
    {
        var d = RacDepartmentPolicy.Create("a","A",new[] {"X"});
        Assert.Throws<InvalidOperationException>(() => RacDepartmentPolicy.Deactivate(d,1));
        Assert.Throws<InvalidOperationException>(() => RacDepartmentPolicy.Deactivate(d with { Essential = true },0));
        Assert.Throws<InvalidOperationException>(() => RacDepartmentPolicy.Merge(d,d,0));
    }
}
