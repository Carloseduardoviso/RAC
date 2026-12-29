using RAC.Application;
using static RAC.Application.RacSyntheticComponentGraph;
namespace RAC.Tests;
public sealed class RacSyntheticComponentGraphTests
{
    private static readonly string[] Nodes=["demo-a","demo-b","demo-c","demo-d"];
    private static Report Run(params Edge[] edges)=>Analyze("SYNTHETIC_ONLY",Nodes,edges);
    [Fact]
    public void Chain_has_no_cycle_or_duplicate()
    {
        var r=Run(new("demo-a","demo-b"),new("demo-b","demo-c"));
        Assert.Empty(r.CyclicGroups);Assert.Empty(r.Duplicates);Assert.Equal(2,r.UniqueEdgeCount);
        Assert.False(r.RuntimeInspected);Assert.False(r.ChangesAuthorized);
    }
    [Fact]
    public void Mutual_and_self_cycles_are_reported_once()
    {
        var r=Run(new("demo-a","demo-b"),new("demo-b","demo-a"),new("demo-b","demo-c"),new("demo-d","demo-d"));
        Assert.Equal(2,r.CyclicGroups.Count);
        Assert.Equal(new[]{"demo-a","demo-b"},r.CyclicGroups[0]);
        Assert.Equal(new[]{"demo-d"},r.CyclicGroups[1]);
    }
    [Fact]
    public void Duplicate_edges_are_counted_without_inflating_unique_count()
    {
        var r=Run(new("demo-a","demo-b"),new("demo-a","demo-b"),new("demo-a","demo-b"),new("demo-b","demo-c"));
        var d=Assert.Single(r.Duplicates);Assert.Equal(3,d.Occurrences);Assert.Equal(2,r.UniqueEdgeCount);
    }
    [Fact]
    public void Three_node_cycle_excludes_downstream_nodes()
    {
        var r=Run(new("demo-a","demo-b"),new("demo-b","demo-c"),new("demo-c","demo-a"),new("demo-c","demo-d"));
        Assert.Equal(new[]{"demo-a","demo-b","demo-c"},Assert.Single(r.CyclicGroups));
    }
    [Fact]
    public void Input_order_does_not_change_report_digest()
    {
        Edge[] edges=[new("demo-a","demo-b"),new("demo-b","demo-c"),new("demo-a","demo-b")];
        var a=Run(edges);var b=Analyze("SYNTHETIC_ONLY",Nodes.Reverse().ToArray(),edges.Reverse().ToArray());
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,Run(edges.Take(2).ToArray()).EvidenceSha256);
    }
    [Fact]
    public void Rejects_undeclared_nodes_duplicate_nodes_and_nonfictional_mode()
    {
        Assert.Throws<ArgumentException>(()=>Run(new Edge("demo-a","demo-unknown")));
        Assert.Throws<ArgumentException>(()=>Analyze("SYNTHETIC_ONLY",["demo-a","demo-a"],[]));
        Assert.Throws<ArgumentException>(()=>Analyze("LIVE",Nodes,[]));
        Assert.Throws<ArgumentException>(()=>Analyze("SYNTHETIC_ONLY",["real-a"],[]));
    }
}
