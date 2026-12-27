using System.Text.Json;
using RAC.Application;

namespace RAC.Tests;

public sealed class RacTechnicalIncidentLearningTests
{
    private static readonly RacBrainScope Engineering=new("DEPARTMENT","engineering");
    private static readonly RacBrainScope Other=new("DEPARTMENT","research");
    private static readonly Guid Incident=Guid.Parse("8fcd0c36-17cc-4390-a546-75201dc69853");
    private static readonly Guid Recorder=Guid.Parse("9b3bbd6e-045a-4937-ac41-52278c4d94fb");
    private static readonly Guid Reviewer=Guid.Parse("11cd38af-7710-4930-a8c6-9e9dfaabacf3");
    private static readonly DateTimeOffset Start=new(2026,12,26,10,0,0,TimeSpan.Zero);
    private static string Hash(char c)=>new(c,64);
    private static RacTechnicalIncidentLearning.Declaration Valid()=>new(Engineering,Incident,new string('a',40),
        Recorder,Reviewer,Hash('A'),Hash('B'),Hash('C'),Hash('D'),Hash('E'),Hash('F'),
        "PASSED","REVIEWED",Start,Start.AddMinutes(1),Start.AddMinutes(2),Start.AddMinutes(3),
        Start.AddMinutes(4),Start.AddDays(1));

    private static void AuthorityFalse(RacTechnicalIncidentLearning.Result result)
    {
        Assert.False(result.ReleaseCommitVerified);Assert.False(result.EvidenceContentVerified);
        Assert.False(result.ReviewerAuthenticated);Assert.False(result.AuthorizationVerified);
        Assert.False(result.LessonValidated);Assert.False(result.BrainPersistenceVerified);
        Assert.False(result.DeploymentAuthorized);Assert.False(result.TradingAuthorized);
    }

    private static void Refused(RacTechnicalIncidentLearning.Result result,string status)
    {
        Assert.Equal(status,result.Status);Assert.False(result.LessonCandidatePresent);
        Assert.Null(result.ReceiptSha256);Assert.Null(result.Envelope);
        AuthorityFalse(result);
        Assert.DoesNotContain("PRIVATE_",JsonSerializer.Serialize(result),StringComparison.Ordinal);
        Assert.DoesNotContain(Incident.ToString("N"),JsonSerializer.Serialize(result),StringComparison.Ordinal);
    }

    [Fact]
    public void Valid_receipt_projects_scoped_incident_release_cause_action_test_review_and_lesson_without_authority()
    {
        var d=Valid();var receipt=RacTechnicalIncidentLearning.Seal(d);
        var result=RacTechnicalIncidentLearning.Inspect(Engineering,receipt,Start.AddMinutes(5));
        Assert.Equal("DECLARED_LEARNING_CANDIDATE",result.Status);Assert.True(result.LessonCandidatePresent);
        Assert.Equal(receipt.ReceiptSha256,result.ReceiptSha256);Assert.Matches("^[A-F0-9]{64}$",receipt.ReceiptSha256);
        AuthorityFalse(result);
        var envelope=Assert.IsType<RacBrainEnvelope>(result.Envelope);
        Assert.Equal(Engineering,envelope.Bundle.Scope);Assert.Equal("EVENT",envelope.Bundle.OriginType);
        Assert.Equal(receipt.ReceiptSha256,envelope.Bundle.OriginSha256);
        Assert.Equal("incident-"+Incident.ToString("N"),envelope.Bundle.OriginReference);
        Assert.Equal(Start.AddMinutes(4),envelope.Bundle.ObservedUtc);
        Assert.Equal(d.ExpiresUtc,envelope.Bundle.ExpiresUtc);
        var snapshot=RacBrainKnowledgeGraph.Project(Engineering,[envelope],Start.AddMinutes(5));
        Assert.Equal("SCOPED_METADATA_ONLY",snapshot.Status);Assert.Empty(snapshot.Reasons);
        var nodes=snapshot.Nodes.ToDictionary(x=>x.Id,x=>x.Type);
        var incident="incident-"+Incident.ToString("N");var release="release-"+d.ReleaseCommit;
        var cause="cause-"+Incident.ToString("N");var action="action-"+Incident.ToString("N");
        var test="test-"+Incident.ToString("N");var review="review-"+Incident.ToString("N");
        var lesson="lesson-"+Incident.ToString("N");
        Assert.Equal("EVENT",nodes[incident]);Assert.Equal("EVIDENCE",nodes[release]);
        Assert.Equal("DECISION",nodes[cause]);Assert.Equal("DECISION",nodes[action]);
        Assert.Equal("EXPERIMENT",nodes[test]);Assert.Equal("DECISION",nodes[review]);Assert.Equal("DECISION",nodes[lesson]);
        Assert.Contains(snapshot.Relations,x=>x.FromId==incident&&x.ToId==release&&x.Type=="REFERENCES"&&x.Basis=="DECLARED_FACT");
        Assert.Contains(snapshot.Relations,x=>x.FromId==incident&&x.ToId=="evidence-"+Hash('A').ToLowerInvariant()&&x.Basis=="DECLARED_FACT");
        Assert.Contains(snapshot.Relations,x=>x.FromId==cause&&x.ToId=="evidence-"+Hash('B').ToLowerInvariant()&&x.Basis=="INFERENCE");
        Assert.Contains(snapshot.Relations,x=>x.FromId==action&&x.ToId=="evidence-"+Hash('C').ToLowerInvariant());
        Assert.Contains(snapshot.Relations,x=>x.FromId==test&&x.ToId=="evidence-"+Hash('D').ToLowerInvariant()&&x.Type=="PRODUCED");
        Assert.Contains(snapshot.Relations,x=>x.FromId==review&&x.ToId=="evidence-"+Hash('E').ToLowerInvariant());
        Assert.Contains(snapshot.Relations,x=>x.FromId==lesson&&x.ToId=="evidence-"+Hash('F').ToLowerInvariant()&&x.Basis=="INFERENCE");
        Assert.All(snapshot.Relations,x=>Assert.Equal(receipt.ReceiptSha256,x.Provenance.OriginSha256));
        var json=JsonSerializer.Serialize(result);
        Assert.DoesNotContain(Recorder.ToString(),json,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Reviewer.ToString(),json,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(json,JsonSerializer.Serialize(RacTechnicalIncidentLearning.Inspect(Engineering,RacTechnicalIncidentLearning.Seal(d),Start.AddMinutes(5))));
        Assert.False(snapshot.AuthorizationVerified);Assert.False(snapshot.OriginContentVerified);
        Assert.False(snapshot.ExecutionAuthorized);Assert.False(snapshot.TradingAuthorized);
    }

    [Theory]
    [InlineData("FAILED","REVIEWED")]
    [InlineData("PASSED","REJECTED")]
    [InlineData("FAILED","REJECTED")]
    public void Negative_or_rejected_results_remain_declared_incidents_without_learning_candidate(string testOutcome,string review)
    {
        var d=Valid() with{TestOutcome=testOutcome,ReviewDisposition=review,LessonEvidenceSha256=null};
        var result=RacTechnicalIncidentLearning.Inspect(Engineering,RacTechnicalIncidentLearning.Seal(d),Start.AddMinutes(5));
        Assert.Equal("DECLARED_NEGATIVE_OR_REJECTED_RESULT",result.Status);Assert.False(result.LessonCandidatePresent);
        AuthorityFalse(result);
        var graph=RacBrainKnowledgeGraph.Project(Engineering,[result.Envelope!],Start.AddMinutes(5));
        Assert.Equal("SCOPED_METADATA_ONLY",graph.Status);
        Assert.Contains(graph.Nodes,x=>x.Id=="incident-"+Incident.ToString("N"));
        Assert.Contains(graph.Nodes,x=>x.Id=="evidence-"+Hash('D').ToLowerInvariant());
        Assert.DoesNotContain(graph.Nodes,x=>x.Id.StartsWith("lesson-",StringComparison.Ordinal));
        Assert.DoesNotContain(graph.Nodes,x=>x.Id=="evidence-"+Hash('F').ToLowerInvariant());
    }

    [Fact]
    public void Source_binding_digest_detects_tamper_and_foreign_partition_never_exposes_details()
    {
        var r=RacTechnicalIncidentLearning.Seal(Valid());
        Refused(RacTechnicalIncidentLearning.Inspect(Other,r,Start.AddMinutes(5)),"SCOPE_NOT_AVAILABLE");
        var tampered=r with{Declaration=r.Declaration with{ReleaseCommit=new string('b',40)}};
        Refused(RacTechnicalIncidentLearning.Inspect(Engineering,tampered,Start.AddMinutes(5)),"INCIDENT_RECEIPT_MISMATCH");
        var invalid=r with{Declaration=r.Declaration with{CauseHypothesisSha256="PRIVATE_SECRET"}};
        Refused(RacTechnicalIncidentLearning.Inspect(Engineering,invalid,Start.AddMinutes(5)),"INCIDENT_DECLARATION_INVALID");
        Refused(RacTechnicalIncidentLearning.Inspect(Other,invalid,Start.AddMinutes(5)),"SCOPE_NOT_AVAILABLE");
        Refused(RacTechnicalIncidentLearning.Inspect(Engineering,null,Start.AddMinutes(5)),"INCIDENT_RECEIPT_UNAVAILABLE");
    }

    [Fact]
    public void Exact_review_and_expiry_boundaries_are_observed_and_offsets_canonicalized()
    {
        var d=Valid();var r=RacTechnicalIncidentLearning.Seal(d);
        Refused(RacTechnicalIncidentLearning.Inspect(Engineering,r,d.ReviewedUtc.AddTicks(-1)),"OUTSIDE_VALIDITY_WINDOW");
        Assert.True(RacTechnicalIncidentLearning.Inspect(Engineering,r,d.ReviewedUtc).LessonCandidatePresent);
        Refused(RacTechnicalIncidentLearning.Inspect(Engineering,r,d.ExpiresUtc),"OUTSIDE_VALIDITY_WINDOW");
        var offset=TimeSpan.FromHours(-4);
        var equivalent=d with{IncidentUtc=d.IncidentUtc.ToOffset(offset),InvestigationUtc=d.InvestigationUtc.ToOffset(offset),
            CorrectiveActionUtc=d.CorrectiveActionUtc.ToOffset(offset),TestUtc=d.TestUtc.ToOffset(offset),
            ReviewedUtc=d.ReviewedUtc.ToOffset(offset),ExpiresUtc=d.ExpiresUtc.ToOffset(offset)};
        Assert.Equal(r.ReceiptSha256,RacTechnicalIncidentLearning.Seal(equivalent).ReceiptSha256);
        Assert.Equal(r, RacTechnicalIncidentLearning.Seal(equivalent));
    }

    [Fact]
    public void Invalid_scope_release_ids_hashes_roles_and_duplicate_evidences_fail_before_sealing()
    {
        var d=Valid();
        foreach(var invalid in new[]{
            d with{Scope=new("AGENT","engineering")},d with{Scope=new("DEPARTMENT","PRIVATE_unsafe")},
            d with{IncidentId=Guid.Empty},d with{RecorderId=Guid.Empty},d with{ReviewerId=d.RecorderId},
            d with{ReleaseCommit="HEAD"},d with{ReleaseCommit=new string('A',40)},d with{ReleaseCommit=new string('0',40)},
            d with{IncidentEvidenceSha256="PRIVATE_RAW"},d with{CauseHypothesisSha256=Hash('a')},
            d with{CorrectiveActionSha256=Hash('0')},d with{TestResultSha256=d.IncidentEvidenceSha256},
            d with{ReviewEvidenceSha256=d.CauseHypothesisSha256},d with{LessonEvidenceSha256=d.ReviewEvidenceSha256}})
        {
            var ex=Assert.Throws<ArgumentException>(()=>RacTechnicalIncidentLearning.Seal(invalid));
            Assert.DoesNotContain("PRIVATE_",ex.Message);
        }
    }

    [Fact]
    public void Invalid_chronology_and_unearned_lesson_never_become_receipt()
    {
        var d=Valid();
        foreach(var invalid in new[]{
            d with{IncidentUtc=default},d with{InvestigationUtc=d.IncidentUtc},
            d with{CorrectiveActionUtc=d.InvestigationUtc.AddTicks(-1)},d with{TestUtc=d.CorrectiveActionUtc},
            d with{ReviewedUtc=d.TestUtc},d with{ExpiresUtc=d.ReviewedUtc},
            d with{ExpiresUtc=d.ReviewedUtc.AddDays(367)},d with{TestOutcome="UNKNOWN"},
            d with{ReviewDisposition="APPROVED"},d with{LessonEvidenceSha256=null},
            d with{TestOutcome="FAILED"},d with{ReviewDisposition="REJECTED"}})
            Assert.Throws<ArgumentException>(()=>RacTechnicalIncidentLearning.Seal(invalid));
    }
}
