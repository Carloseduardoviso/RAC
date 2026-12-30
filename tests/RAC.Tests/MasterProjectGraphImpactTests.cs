using RAC.MasterCli;
using Edge=RAC.MasterCli.MasterArchitectureGuard.Edge;

namespace RAC.Tests;

public sealed class MasterProjectGraphImpactTests
{
    private static MasterProjectGraph.Report Graph(string[] nodes,params Edge[] edges)=>
        new(new('a',40),true,"LITERAL_GRAPH",true,true,new string('B',64),null,nodes,edges,[]);

    [Fact]
    public void Chain_distinguishes_direct_and_indirect_dependencies_and_dependents()
    {
        var r=MasterProjectGraphImpact.Analyze(Graph(["A","B","C"],new("A","B"),new("B","C")));
        Assert.True(r.AnalysisComplete);
        var a=r.Projects.Single(p=>p.Project=="A");
        Assert.Equal(new[]{"B"},a.DirectDependencies);
        Assert.Equal(new[]{"C"},a.IndirectDependencies);
        var c=r.Projects.Single(p=>p.Project=="C");
        Assert.Equal(new[]{"B"},c.DirectDependents);
        Assert.Equal(new[]{"A"},c.IndirectDependents);
        Assert.Empty(r.AlternativePathReferences);
        Assert.False(r.RuntimeImpactVerified);
        Assert.False(r.DeploymentAuthorized);
    }

    [Fact]
    public void Alternative_path_reference_is_advisory_not_a_removal()
    {
        var r=MasterProjectGraphImpact.Analyze(Graph(["A","B","C"],
            new("A","B"),new("B","C"),new("A","C")));
        var candidate=Assert.Single(r.AlternativePathReferences);
        Assert.Equal(new Edge("A","C"),candidate);
        Assert.False(r.ChangesAuthorized);
        Assert.Empty(r.Projects.Single(p=>p.Project=="A").IndirectDependencies);
    }

    [Fact]
    public void Isolated_nodes_remain_in_the_inventory()
    {
        var r=MasterProjectGraphImpact.Analyze(Graph(["A","B","C"],new Edge("A","B")));
        var c=r.Projects.Single(p=>p.Project=="C");
        Assert.Empty(c.DirectDependencies);
        Assert.Empty(c.DirectDependents);
        Assert.True(c.Isolated);
    }

    [Fact]
    public void Cycles_are_grouped_without_treating_cycle_edges_as_removal_candidates()
    {
        var r=MasterProjectGraphImpact.Analyze(Graph(["A","B","C","D"],
            new("A","B"),new("B","A"),new("B","C"),new("D","D")));
        Assert.Equal(new[]{"A","B"},r.CyclicGroups[0]);
        Assert.Equal(new[]{"D"},r.CyclicGroups[1]);
        Assert.Empty(r.AlternativePathReferences);
        Assert.DoesNotContain("A",r.Projects.Single(p=>p.Project=="A").IndirectDependencies);
    }

    [Fact]
    public void Incomplete_or_filtered_graph_does_not_produce_partial_impact()
    {
        var g=Graph(["A","B"],new Edge("A","B"));
        foreach(var input in new[]{g with{ProjectDiscoveryComplete=false},g with{LiteralGraphCompliant=false},
            g with{Project="A"},g with{Edges=[new("A","C")]}})
        {
            var r=MasterProjectGraphImpact.Analyze(input);
            Assert.False(r.AnalysisComplete);
            Assert.Empty(r.Projects);
            Assert.Empty(r.AlternativePathReferences);
        }
    }

    [Fact]
    public void Analysis_is_order_independent_and_keeps_source_graph_digest()
    {
        var a=MasterProjectGraphImpact.Analyze(Graph(["A","B","C"],new("A","B"),new("B","C")));
        var b=MasterProjectGraphImpact.Analyze(Graph(["C","B","A"],new("B","C"),new("A","B")));
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        Assert.Equal(new string('B',64),a.GraphSha256);
    }
}
