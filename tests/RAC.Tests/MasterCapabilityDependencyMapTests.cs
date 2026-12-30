using RAC.MasterCli;
using Entry=RAC.MasterCli.MasterCapabilityCatalog.CatalogEntry;
using Catalog=RAC.MasterCli.MasterCapabilityCatalog.CatalogReport;
using Edge=RAC.MasterCli.MasterArchitectureGuard.Edge;

namespace RAC.Tests;

public sealed class MasterCapabilityDependencyMapTests
{
    private const string App="src/App/App.csproj", Domain="src/Domain/Domain.csproj",
        Library="src/Library/Library.csproj", Nested="src/App/Nested/Nested.csproj";
    private static Entry Capability(string id,string source)=>
        new(id,"FERRAMENTA","Example",source,"CODIGO_FONTE_EXISTENTE","REVISAO_HUMANA_PENDENTE","Review",false,false);
    private static Catalog Categories(params Entry[] entries)=>
        new(1,"SOMENTE_LEITURA","references",entries.Length,0,0,entries.Length,0,entries);
    private static MasterProjectGraphImpact.Report Impact(params Edge[] edges)=>
        MasterProjectGraphImpact.Analyze(new(new string('a',40),true,"LITERAL_GRAPH",true,true,
            new string('B',64),null,[App,Domain,Library,Nested],edges,[]));

    [Fact]
    public void Catalog_rows_are_bound_to_owning_project_and_existing_transitive_graph()
    {
        var result=MasterCapabilityDependencyMap.Analyze(Categories(Capability("CAT-1","src/App/Foo.cs")),
            Impact(new("src/App/App.csproj",Library),new(Library,Domain)));
        Assert.True(result.MappingComplete);
        var row=Assert.Single(result.Capabilities);
        Assert.Equal(App,row.Project);
        Assert.Equal(new[]{Library},row.DirectDependencies);
        Assert.Equal(new[]{Domain},row.IndirectDependencies);
        Assert.False(row.CapabilityRuntimeVerified);
        Assert.False(result.DeploymentAuthorized);
    }

    [Fact]
    public void Nested_projects_use_the_closest_directory_not_a_prefix_collision()
    {
        var result=MasterCapabilityDependencyMap.Analyze(Categories(
            Capability("CAT-1","src/App/Nested/Sub/File.cs"),
            Capability("CAT-2","src/ApplicationOther/File.cs")),Impact());
        Assert.Equal(Nested,result.Capabilities.Single(x=>x.Id=="CAT-1").Project);
        Assert.Null(result.Capabilities.Single(x=>x.Id=="CAT-2").Project);
        Assert.False(result.MappingComplete);
        Assert.Equal(new[]{"CAT-2"},result.UnmappedIds);
    }

    [Fact]
    public void Grouping_by_project_counts_each_catalog_id_once()
    {
        var result=MasterCapabilityDependencyMap.Analyze(Categories(
            Capability("CAT-1","src/App/One.cs"),Capability("CAT-2","src/App/Two.cs"),
            Capability("CAT-3","src/Domain/One.cs")),Impact());
        Assert.Equal(3,result.Capabilities.Count);
        var group=result.ProjectGroups.Single(x=>x.Project==App);
        Assert.Equal(new[]{"CAT-1","CAT-2"},group.CapabilityIds);
        Assert.Equal(2,result.ProjectGroups.Count);
        Assert.Equal(0,result.HomologatedCapabilities);
    }

    [Fact]
    public void Incomplete_graph_does_not_claim_mapping()
    {
        var r=MasterCapabilityDependencyMap.Analyze(Categories(Capability("CAT-1","src/App/One.cs")),
            Impact() with{AnalysisComplete=false});
        Assert.False(r.MappingComplete);
        Assert.Empty(r.Capabilities);
    }

    [Fact]
    public void Duplicate_capability_identity_is_not_counted_twice()
    {
        var entry=Capability("CAT-1","src/App/One.cs");
        Assert.Throws<ArgumentException>(()=>MasterCapabilityDependencyMap.Analyze(Categories(entry,entry),Impact()));
    }

    [Fact]
    public void Mapping_digest_is_stable_and_binds_graph_and_catalog()
    {
        var a=Capability("CAT-1","src/App/One.cs");
        var b=Capability("CAT-2","src/Domain/Two.cs");
        var graph=Impact(new Edge(App,Domain));
        var first=MasterCapabilityDependencyMap.Analyze(Categories(a,b),graph);
        Assert.Equal(first.EvidenceSha256,MasterCapabilityDependencyMap.Analyze(Categories(b,a),graph).EvidenceSha256);
        Assert.NotEqual(first.EvidenceSha256,MasterCapabilityDependencyMap.Analyze(Categories(a,b),Impact()).EvidenceSha256);
        Assert.NotEqual(first.EvidenceSha256,MasterCapabilityDependencyMap.Analyze(Categories(a with{arquivoFonte="src/App/Another.cs"},b),graph).EvidenceSha256);
    }
}
