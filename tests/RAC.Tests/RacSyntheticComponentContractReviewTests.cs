using RAC.Application;
using static RAC.Application.RacSyntheticDataContractComparison;
using Edge=RAC.Application.RacSyntheticComponentGraph.Edge;
using Review=RAC.Application.RacSyntheticComponentContractReview;

namespace RAC.Tests;

public sealed class RacSyntheticComponentContractReviewTests
{
    private static readonly string[] Nodes=["demo-a","demo-b","demo-c","demo-d"];
    private static readonly Edge AB=new("demo-a","demo-b"),BC=new("demo-b","demo-c"),CD=new("demo-c","demo-d");
    private static readonly Field Label=new("demo-label",FieldType.Text,true,false,80);
    private static readonly Field Optional=new("demo-optional",FieldType.Integer,false,true,null);
    private static RacSyntheticDataContractRegistry.Registry Registry()=>RacSyntheticDataContractRegistry.Build("SYNTHETIC_ONLY",
        [new("demo-record",1,[Label]),new("demo-record",2,[Label,Optional]),
         new("demo-record",3,[Label,Optional with { Required=true }])]);
    private static Review.Report Run(Edge[] edges,params Review.Binding[] bindings)=>
        Review.Build("SYNTHETIC_ONLY",Nodes,edges,Registry(),bindings);

    [Fact]
    public void Declared_history_joins_edges_and_retains_all_adjacent_changes()
    {
        var r=Run([AB,BC],new Review.Binding(AB,"demo-record",1,2),new(BC,"demo-record",1,3));
        Assert.Equal(2,r.Rows.Count);
        Assert.Equal("DECLARED_CHAIN_COMPATIBLE",r.Rows[0].Status);
        Assert.Equal("DECLARED_CHAIN_HAS_BREAKING_CHANGE",r.Rows[1].Status);
        Assert.Equal(2,r.Rows[1].TransitionDigests.Count);
        Assert.Equal(1,r.Rows[1].BreakingTransitions);
        Assert.False(r.RuntimeInspected);
        Assert.False(r.DeploymentAuthorized);
    }

    [Fact]
    public void Missing_binding_unavailable_version_and_same_version_remain_distinct()
    {
        var r=Run([AB,BC,CD],new(BC,"demo-record",1,9),new(CD,"demo-record",2,2));
        Assert.Equal("BINDING_UNDECLARED",r.Rows[0].Status);
        Assert.Equal("VERSION_UNAVAILABLE",r.Rows[1].Status);
        Assert.Equal("SAME_DECLARATION",r.Rows[2].Status);
        Assert.All(r.Rows,x=>Assert.Empty(x.TransitionDigests));
        Assert.Null(r.Rows[0].BreakingTransitions);
        Assert.Null(r.Rows[1].BreakingTransitions);
        Assert.Equal(0,r.Rows[2].BreakingTransitions);
    }

    [Fact]
    public void Duplicate_graph_edges_and_cycles_remain_visible_without_duplicate_contract_rows()
    {
        var r=Run([AB,AB,new("demo-b","demo-a")],new Review.Binding(AB,"demo-record",1,2));
        Assert.Equal(2,r.Graph.UniqueEdgeCount);
        Assert.Equal(2,Assert.Single(r.Graph.Duplicates).Occurrences);
        Assert.Single(r.Graph.CyclicGroups);
        Assert.Equal(2,r.Rows.Count);
        Assert.False(r.ChangesAuthorized);
    }

    [Fact]
    public void Evidence_is_order_independent_and_binds_contract_and_graph()
    {
        var bindings=new Review.Binding[]{new Review.Binding(AB,"demo-record",1,2),new(BC,"demo-record",2,3)};
        var one=Run([AB,BC],bindings);
        var two=Review.Build("SYNTHETIC_ONLY",Nodes.Reverse().ToArray(),[BC,AB],Registry(),bindings.Reverse().ToArray());
        Assert.Equal(one.EvidenceSha256,two.EvidenceSha256);
        Assert.NotEqual(one.EvidenceSha256,Run([AB,AB,BC],bindings).EvidenceSha256);
        Assert.NotEqual(one.EvidenceSha256,Run([AB,BC],bindings[0] with { ToVersion=3 },bindings[1]).EvidenceSha256);
    }

    [Fact]
    public void Rejects_ambiguous_or_out_of_scope_bindings_and_reverse_version_range()
    {
        var b=new Review.Binding(AB,"demo-record",1,2);
        Assert.Throws<ArgumentException>(()=>Run([AB],b,b));
        Assert.Throws<ArgumentException>(()=>Run([AB],b with { Edge=BC }));
        Assert.Throws<ArgumentException>(()=>Run([AB],b with { ContractId="external-record" }));
        Assert.Throws<ArgumentException>(()=>Run([AB],b with { FromVersion=3,ToVersion=1 }));
        Assert.Throws<ArgumentException>(()=>Review.Build("LIVE",Nodes,[AB],Registry(),[b]));
    }

    [Fact]
    public void Canonical_snapshot_reload_reproduces_the_same_read_only_review()
    {
        using var stream=new MemoryStream();
        RacSyntheticDataContractSnapshot.Write(stream,Registry());
        stream.Position=0;
        var restored=RacSyntheticDataContractSnapshot.Read(stream);
        var before=Run([AB],new Review.Binding(AB,"demo-record",1,3));
        var after=Review.Build("SYNTHETIC_ONLY",Nodes,[AB],restored,[new Review.Binding(AB,"demo-record",1,3)]);
        Assert.Equal(before.EvidenceSha256,after.EvidenceSha256);
        Assert.Equal(before.Rows[0].TransitionDigests,after.Rows[0].TransitionDigests);
    }
}