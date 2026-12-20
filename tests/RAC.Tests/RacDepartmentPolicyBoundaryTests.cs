using RAC.Application;
using Xunit;

public sealed class RacDepartmentPolicyBoundaryTests
{
    [Theory]
    [InlineData("a\nb","Valid")]
    [InlineData("valid","A\tB")]
    public void RejectsControlCharacters(string id,string name)
        => Assert.Throws<ArgumentException>(()=>RacDepartmentPolicy.Create(id,name,["X"]));

    [Fact]
    public void RejectsOversizedIdentity()
        => Assert.Throws<ArgumentException>(()=>RacDepartmentPolicy.Create(new string('a',81),"Valid",["X"]));

    [Fact]
    public void RejectsMergeOfEquivalentIdentities()
    {
        var a=RacDepartmentPolicy.Create("research","Research",["X"]);
        Assert.Throws<InvalidOperationException>(()=>RacDepartmentPolicy.Merge(a,a with { Id=" RESEARCH " },0));
    }
}
