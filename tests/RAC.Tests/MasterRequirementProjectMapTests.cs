using RAC.MasterCli;
using Edge=RAC.MasterCli.MasterArchitectureGuard.Edge;
using Mapping=RAC.MasterCli.MasterRequirementProjectMap;

namespace RAC.Tests;

public sealed class MasterRequirementProjectMapTests
{
    private const string App="src/App/App.csproj", Domain="src/Domain/Domain.csproj",
        Test="tests/Unit/Unit.csproj";
    private static MasterProjectGraphImpact.Report Impact()=>
        MasterProjectGraphImpact.Analyze(new(new string('a',40),true,"LITERAL_GRAPH",true,true,
            new string('B',64),null,[App,Domain,Test],[new(App,Domain),new(Test,App)],[]));

    [Fact]
    public void Requirement_maps_code_and_test_projects_separately()
    {
        var r=Mapping.Analyze([new("demo-a",["src/App/Feature.cs"],["tests/Unit/FeatureTests.cs"])],Impact());
        Assert.True(r.AnalysisComplete);
        var row=Assert.Single(r.Requirements);
        Assert.Equal(new[]{App},row.CodeProjects);
        Assert.Equal(new[]{Test},row.TestProjects);
        Assert.Equal(new[]{Domain},row.CodeProjectDependencies);
        Assert.False(row.BehaviorVerified);
        Assert.False(r.HomologationVerified);
    }

    [Fact]
    public void Files_outside_project_are_preserved_as_unmapped_not_guessed()
    {
        var r=Mapping.Analyze([new("demo-a",["tools/Check.ps1"],["tests/frontend/check.test.js"])],Impact());
        var row=Assert.Single(r.Requirements);
        Assert.Empty(row.CodeProjects);Assert.Empty(row.TestProjects);
        Assert.Equal(new[]{"tools/Check.ps1"},row.UnmappedCodePaths);
        Assert.Equal(new[]{"tests/frontend/check.test.js"},row.UnmappedTestPaths);
        Assert.Equal(0,r.WithCodeProject);
        Assert.Equal(0,r.WithTestProject);
        Assert.True(r.AnalysisComplete);
    }

    [Fact]
    public void Multiple_paths_in_one_project_do_not_inflate_requirement_count()
    {
        var r=Mapping.Analyze([new("demo-a",["src/App/A.cs","src/App/B.cs"],["tests/Unit/A.cs"]),
            new("demo-b",["src/App/C.cs"],["tests/Unit/B.cs"])],Impact());
        Assert.Equal(2,r.TotalRequirements);
        Assert.Equal(2,r.WithCodeProject);
        Assert.Equal(2,r.WithTestProject);
        Assert.Equal(new[]{"demo-a","demo-b"},r.ProjectGroups.Single(x=>x.Project==App).CodeRequirementIds);
        Assert.Equal(new[]{"demo-a","demo-b"},r.ProjectGroups.Single(x=>x.Project==Test).TestRequirementIds);
    }

    [Fact]
    public void Partial_project_coverage_is_reported_per_path()
    {
        var r=Mapping.Analyze([new("demo-a",["src/App/A.cs","tools/Check.ps1"],["tests/Unit/A.cs"])],Impact());
        Assert.Equal(1,r.WithCodeProject);
        Assert.Equal(0,r.AllCodePathsMapped);
        Assert.Equal(1,r.AllTestPathsMapped);
        Assert.Equal(new[]{"tools/Check.ps1"},Assert.Single(r.Requirements).UnmappedCodePaths);
    }

    [Fact]
    public void Duplicate_identity_and_incomplete_graph_do_not_claim_coverage()
    {
        var row=new Mapping.Reference("demo-a",["src/App/A.cs"],["tests/Unit/A.cs"]);
        Assert.Throws<ArgumentException>(()=>Mapping.Analyze([row,row],Impact()));
        var r=Mapping.Analyze([row],Impact() with{AnalysisComplete=false});
        Assert.False(r.AnalysisComplete);Assert.Empty(r.Requirements);
        Assert.False(r.HomologationVerified);
    }

    [Fact]
    public void Digest_is_stable_for_equivalent_order_and_varies_with_mapping()
    {
        var x=new Mapping.Reference("demo-a",["src/App/A.cs","src/App/B.cs"],["tests/Unit/A.cs"]);
        var y=new Mapping.Reference("demo-b",["src/Domain/B.cs"],["tests/Unit/B.cs"]);
        var a=Mapping.Analyze([x,y],Impact());
        var b=Mapping.Analyze([y,x with{CodePaths=x.CodePaths.Reverse().ToArray()}],Impact());
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,Mapping.Analyze([x with{CodePaths=["src/App/C.cs"]},y],Impact()).EvidenceSha256);
    }
}
