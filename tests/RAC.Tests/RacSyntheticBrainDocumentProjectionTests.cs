using System.Security.Cryptography;
using System.Text.Json;
using RAC.Application;
using Component=RAC.Application.RacSyntheticComponentGraph;
namespace RAC.Tests;

/// <summary>Manually supplied fictional graph-document projection for human review.
/// No Graphify extraction, agent runtime, memory retrieval or permission change.</summary>
public sealed class RacSyntheticBrainDocumentProjectionTests
{
    private static readonly DateTimeOffset At=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static readonly RacBrainScope Scope=new("DEPARTMENT","demo-department");
    private static RacBrainEnvelope Fixture(string source,string origin,RacBrainNodeClaim[] nodes,RacBrainRelationClaim[] edges)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new {Nodes=nodes,Relations=edges});
        var read=JsonSerializer.Deserialize<GraphDocument>(bytes)!;
        return RacBrainKnowledgeGraph.Seal(new RacBrainBundle(Scope,source,origin,"demo-document",
            Convert.ToHexString(SHA256.HashData(bytes)),At.AddHours(-1),At.AddHours(1),read.Nodes,read.Relations));
    }
    private sealed record GraphDocument(RacBrainNodeClaim[] Nodes,RacBrainRelationClaim[] Relations);
    private static RacBrainSnapshot Project(params RacBrainEnvelope[] items)=>RacBrainKnowledgeGraph.Project(Scope,items,At);
    private static void Safe(RacBrainSnapshot report)
    {
        Assert.False(report.AuthorizationVerified);
        Assert.False(report.OriginContentVerified);
        Assert.False(report.ExecutionAuthorized);
        Assert.False(report.TradingAuthorized);
    }

    [Fact]
    public void Fictional_technical_graph_round_trip_keeps_component_relations_and_origin_hash()
    {
        RacBrainNodeClaim[] nodes=[new("demo-a","COMPONENT"),new("demo-b","COMPONENT")];
        RacBrainRelationClaim[] links=[new("demo-a","demo-b","DEPENDS_ON","DECLARED_FACT")];
        var original=Fixture("demo-technical","REGISTRY",nodes,links);
        var serialized=JsonSerializer.SerializeToUtf8Bytes(original);
        var restored=JsonSerializer.Deserialize<RacBrainEnvelope>(serialized)!;
        var result=Project(restored);
        Assert.Equal("SCOPED_METADATA_ONLY",result.Status);
        Assert.Equal(2,result.Nodes.Count);
        var relation=Assert.Single(result.Relations);
        Assert.Equal(original.Bundle.OriginSha256,relation.Provenance.OriginSha256);
        Assert.Equal("DEPENDS_ON",relation.Type);
        Safe(result);
    }

    [Fact]
    public void Existing_component_analysis_receives_only_fictional_document_nodes_and_edges()
    {
        var f=Fixture("demo-technical","REGISTRY",[new("demo-a","COMPONENT"),new("demo-b","COMPONENT"),
             new("demo-c","COMPONENT")],
            [new("demo-a","demo-b","DEPENDS_ON","DECLARED_FACT"),new("demo-b","demo-c","DEPENDS_ON","DECLARED_FACT")]);
        var projected=Project(f);
        var report=Component.Analyze("SYNTHETIC_ONLY",projected.Nodes.Select(x=>x.Id).ToArray(),
            projected.Relations.Select(x=>new Component.Edge(x.FromId,x.ToId)).ToArray());
        Assert.Equal(2,report.UniqueEdgeCount);
        Assert.Empty(report.CyclicGroups);
        Assert.False(report.RuntimeInspected);
        Assert.False(report.ChangesAuthorized);
        Safe(projected);
    }

    [Fact]
    public void Institutional_labels_are_documentary_membership_only()
    {
        var result=Project(Fixture("demo-institution","REGISTRY",
            [new("demo-member","AGENT"),new("demo-department","DEPARTMENT")],
            [new("demo-member","demo-department","MEMBER_OF","DECLARED_FACT")]));
        Assert.Equal("MEMBER_OF",Assert.Single(result.Relations).Type);
        Safe(result);
    }

    [Fact]
    public void Research_document_relationships_preserve_declared_provenance_without_using_knowledge()
    {
        var result=Project(Fixture("demo-research","RESEARCH",
            [new("demo-experiment","EXPERIMENT"),new("demo-evidence","EVIDENCE")],
            [new("demo-experiment","demo-evidence","PRODUCED","DECLARED_FACT")]));
        var relation=Assert.Single(result.Relations);
        Assert.Equal("RESEARCH",relation.Provenance.OriginType);
        Assert.Equal("PRODUCED",relation.Type);
        Safe(result);
    }

    [Fact]
    public void Expired_fictional_documents_do_not_supply_a_current_graph()
    {
        var f=Fixture("demo-expired","REGISTRY",[new("demo-a","COMPONENT")],[]);
        var report=RacBrainKnowledgeGraph.Project(Scope,[f],At.AddHours(2));
        Assert.Empty(report.Nodes);
        Assert.Contains("OUTSIDE_VALIDITY_WINDOW",report.Reasons);
        Safe(report);
    }
}
