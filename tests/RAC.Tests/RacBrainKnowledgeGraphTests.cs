using RAC.Application;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacBrainKnowledgeGraphTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static readonly RacBrainScope Agent=new("AGENT","rebeca");
    private static readonly RacBrainScope Other=new("AGENT","carlos");
    private static readonly RacBrainScope Department=new("DEPARTMENT","research");
    private static RacBrainEnvelope Bundle(RacBrainScope scope,string id,RacBrainNodeClaim[] nodes,RacBrainRelationClaim[] edges)
        =>RacBrainKnowledgeGraph.Seal(new RacBrainBundle(scope,id,"COMMIT","commit-1",new string('A',64),
            Now.AddHours(-1),Now.AddHours(1),nodes,edges));
    private static readonly RacBrainNodeClaim Decision=new("decision-1","DECISION");
    private static readonly RacBrainNodeClaim Evidence=new("evidence-1","EVIDENCE");
    private static readonly RacBrainRelationClaim Link=new("decision-1","evidence-1","REFERENCES","DECLARED_FACT");

    [Fact]
    public void ProjectsTypedScopedGraphWithDeterministicDigestAndDeclaredProvenanceOnly()
    {
        var first=Bundle(Agent,"origin-a",[Decision,Evidence],[Link]);
        var second=Bundle(Agent,"origin-b",[Decision,Evidence],[Link with {Basis="INFERENCE"}]);
        var report=RacBrainKnowledgeGraph.Project(Agent,[first,second,first],Now);
        Assert.Equal("SCOPED_METADATA_ONLY",report.Status);
        Assert.Equal(2,report.Nodes.Count);
        Assert.Equal(2,report.Relations.Count);
        Assert.Contains(report.Relations,x=>x.Basis=="INFERENCE");
        Assert.Contains(report.Relations,x=>x.Basis=="DECLARED_FACT");
        Assert.All(report.Relations,x=>Assert.Equal(new string('A',64),x.Provenance.OriginSha256));
        Assert.False(report.AuthorizationVerified);
        Assert.False(report.OriginContentVerified);
        Assert.False(report.ExecutionAuthorized);
        Assert.False(report.TradingAuthorized);
        Assert.Equal(report.SnapshotSha256,RacBrainKnowledgeGraph.Project(Agent,[second,first],Now).SnapshotSha256);
        Assert.Equal(first.BundleSha256,Bundle(Agent,"origin-a",[Evidence,Decision],[Link]).BundleSha256);
    }

    [Fact]
    public void ForeignScopeDoesNotAlterOutputOrRevealHiddenIdsEvenWhenInvalid()
    {
        var own=Bundle(Agent,"origin-a",[Decision,Evidence],[Link,new("decision-1","private-hidden","REFERENCES","DECLARED_FACT")]);
        var hidden=Bundle(Other,"hidden-origin",[new("private-hidden","EVIDENCE")],[]);
        var dept=Bundle(Department,"department-origin",[new("private-hidden","EVIDENCE")],[]);
        var alone=RacBrainKnowledgeGraph.Project(Agent,[own],Now);
        var combined=RacBrainKnowledgeGraph.Project(Agent,[own,hidden with {BundleSha256="invalid"},dept],Now);
        Assert.Equal(alone.SnapshotSha256,combined.SnapshotSha256);
        Assert.Equal("PARTIAL_QUARANTINED",combined.Status);
        Assert.Contains("MISSING_SCOPED_ENDPOINT",combined.Reasons);
        Assert.Single(combined.Relations);
        Assert.DoesNotContain("private-hidden",JsonSerializer.Serialize(combined));
        Assert.DoesNotContain("hidden-origin",JsonSerializer.Serialize(combined));
        Assert.DoesNotContain("department-origin",JsonSerializer.Serialize(combined));
    }

    [Fact]
    public void QuarantinesTamperedExpiredConflictingAndInvalidRelationClaims()
    {
        var valid=Bundle(Agent,"good",[Decision,Evidence],[Link]);
        var tampered=Bundle(Agent,"tamper",[Decision,Evidence],[Link]);
        tampered=tampered with {Bundle=tampered.Bundle with {OriginReference="altered-ref"}};
        var expired=RacBrainKnowledgeGraph.Seal(valid.Bundle with {SourceId="expired",ObservedUtc=Now.AddHours(-2),ExpiresUtc=Now});
        var colliding=Bundle(Agent,"duplicate",[Decision],[]);
        var collision=Bundle(Agent,"duplicate",[Evidence],[]);
        var wrongRelation=Bundle(Agent,"wrong-relation",[Decision,Evidence],[Link with {Type="DEPENDS_ON"}]);
        var report=RacBrainKnowledgeGraph.Project(Agent,[valid,tampered,expired,colliding,collision,wrongRelation],Now);
        Assert.Equal("PARTIAL_QUARANTINED",report.Status);
        Assert.Contains("BUNDLE_DIGEST_MISMATCH",report.Reasons);
        Assert.Contains("OUTSIDE_VALIDITY_WINDOW",report.Reasons);
        Assert.Contains("CONFLICTING_SOURCE_ID",report.Reasons);
        Assert.Contains("RELATION_TYPE_MISMATCH",report.Reasons);
        Assert.Single(report.Relations);
        Assert.Equal("good",report.Relations[0].Provenance.SourceId);
    }

    [Fact]
    public void ConflictingNodeTypeCannotBeUsedAsEndpointAndNoFreeTextIsAccepted()
    {
        var one=Bundle(Agent,"first",[Decision,Evidence],[Link]);
        var two=Bundle(Agent,"second",[new("evidence-1","COMPONENT")],[]);
        var conflict=RacBrainKnowledgeGraph.Project(Agent,[one,two],Now);
        Assert.Contains("CONFLICTING_NODE_TYPE",conflict.Reasons);
        Assert.DoesNotContain(conflict.Nodes,x=>x.Id=="evidence-1");
        Assert.Empty(conflict.Relations);
        Assert.Throws<ArgumentException>(()=>Bundle(Agent,"invalid",[new("secret API key 123","EVIDENCE")],[]));
        Assert.Throws<ArgumentException>(()=>RacBrainKnowledgeGraph.Project(new("OWNER","root"),[one],Now));
    }
}
