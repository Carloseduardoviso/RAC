using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Declared technical incident and learning-candidate receipt for an already
/// scoped Brain projection. A digest binds metadata, not evidence custody,
/// identity, independent review, policy approval or actual release state.
/// No reading repositories or evidence, persistence, execution or deployment.
/// </summary>
public static class RacTechnicalIncidentLearning
{
    public sealed record Declaration(RacBrainScope Scope,Guid IncidentId,string ReleaseCommit,Guid RecorderId,Guid ReviewerId,
        string IncidentEvidenceSha256,string CauseHypothesisSha256,string CorrectiveActionSha256,string TestResultSha256,
        string ReviewEvidenceSha256,string? LessonEvidenceSha256,string TestOutcome,string ReviewDisposition,
        DateTimeOffset IncidentUtc,DateTimeOffset InvestigationUtc,DateTimeOffset CorrectiveActionUtc,DateTimeOffset TestUtc,
        DateTimeOffset ReviewedUtc,DateTimeOffset ExpiresUtc);
    public sealed record Receipt(Declaration Declaration,string ReceiptSha256);
    public sealed record Result(string Status,string? ReceiptSha256,RacBrainEnvelope? Envelope,bool LessonCandidatePresent)
    {
        public bool ReleaseCommitVerified=>false;
        public bool EvidenceContentVerified=>false;
        public bool ReviewerAuthenticated=>false;
        public bool AuthorizationVerified=>false;
        public bool LessonValidated=>false;
        public bool BrainPersistenceVerified=>false;
        public bool DeploymentAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Receipt Seal(Declaration declaration)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        if(!ValidScope(declaration.Scope)||declaration.IncidentId==Guid.Empty||declaration.RecorderId==Guid.Empty||
            declaration.ReviewerId==Guid.Empty||declaration.RecorderId==declaration.ReviewerId||
            !ValidCommit(declaration.ReleaseCommit)||
            declaration.TestOutcome is not ("PASSED" or "FAILED")||declaration.ReviewDisposition is not ("REVIEWED" or "REJECTED")||
            declaration.IncidentUtc==default||declaration.InvestigationUtc==default||declaration.CorrectiveActionUtc==default||
            declaration.TestUtc==default||declaration.ReviewedUtc==default||declaration.ExpiresUtc==default||
            declaration.IncidentUtc>=declaration.InvestigationUtc||declaration.InvestigationUtc>=declaration.CorrectiveActionUtc||
            declaration.CorrectiveActionUtc>=declaration.TestUtc||declaration.TestUtc>=declaration.ReviewedUtc||
            declaration.ReviewedUtc>=declaration.ExpiresUtc||
            declaration.ExpiresUtc-declaration.ReviewedUtc>TimeSpan.FromDays(366))
            throw new ArgumentException("Invalid technical incident declaration.",nameof(declaration));

        var positive=HasCandidate(declaration);
        if(positive!=(declaration.LessonEvidenceSha256 is not null))
            throw new ArgumentException("Invalid technical incident declaration.",nameof(declaration));
        var evidence=new List<string?>{declaration.IncidentEvidenceSha256,declaration.CauseHypothesisSha256,
            declaration.CorrectiveActionSha256,declaration.TestResultSha256,declaration.ReviewEvidenceSha256};
        if(positive)evidence.Add(declaration.LessonEvidenceSha256);
        if(evidence.Any(x=>!ValidDigest(x))||evidence.Distinct(StringComparer.Ordinal).Count()!=evidence.Count)
            throw new ArgumentException("Invalid technical incident declaration.",nameof(declaration));

        var canonical=declaration with {
            IncidentUtc=declaration.IncidentUtc.ToUniversalTime(),InvestigationUtc=declaration.InvestigationUtc.ToUniversalTime(),
            CorrectiveActionUtc=declaration.CorrectiveActionUtc.ToUniversalTime(),TestUtc=declaration.TestUtc.ToUniversalTime(),
            ReviewedUtc=declaration.ReviewedUtc.ToUniversalTime(),ExpiresUtc=declaration.ExpiresUtc.ToUniversalTime()
        };
        return new(canonical,Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new{Schema="RAC_TECHNICAL_INCIDENT_LEARNING_V1",Declaration=canonical}))));
    }

    /// <summary>Metadata only; the caller must authenticate and authorize its scope first.</summary>
    public static Result Inspect(RacBrainScope scope,Receipt? receipt,DateTimeOffset asOf)
    {
        static Result Refused(string status)=>new(status,null,null,false);
        if(!ValidScope(scope))return Refused("SCOPE_NOT_AVAILABLE");
        if(receipt is null)return Refused("INCIDENT_RECEIPT_UNAVAILABLE");
        // Filter before validating an unrelated declaration or publishing its digest.
        if(receipt.Declaration?.Scope!=scope)return Refused("SCOPE_NOT_AVAILABLE");
        Receipt canonical;
        try{canonical=Seal(receipt.Declaration);}
        catch(ArgumentException){return Refused("INCIDENT_DECLARATION_INVALID");}
        if(!string.Equals(canonical.ReceiptSha256,receipt.ReceiptSha256,StringComparison.Ordinal))
            return Refused("INCIDENT_RECEIPT_MISMATCH");
        asOf=asOf.ToUniversalTime();
        var declaration=canonical.Declaration;
        if(asOf<declaration.ReviewedUtc||asOf>=declaration.ExpiresUtc)
            return Refused("OUTSIDE_VALIDITY_WINDOW");

        var id=declaration.IncidentId.ToString("N");
        var incident="incident-"+id;var release="release-"+declaration.ReleaseCommit;
        var cause="cause-"+id;var action="action-"+id;var test="test-"+id;var review="review-"+id;
        var nodes=new List<RacBrainNodeClaim>{new(incident,"EVENT"),new(release,"EVIDENCE"),new(cause,"DECISION"),
            new(action,"DECISION"),new(test,"EXPERIMENT"),new(review,"DECISION")};
        var relations=new List<RacBrainRelationClaim>{new(incident,release,"REFERENCES","DECLARED_FACT")};

        string Evidence(string hash)
        {
            var evidenceId="evidence-"+hash.ToLowerInvariant();
            nodes.Add(new(evidenceId,"EVIDENCE"));return evidenceId;
        }
        void Link(string from,string to,string relation="REFERENCES",string basis="DECLARED_FACT")=>
            relations.Add(new(from,to,relation,basis));

        var incidentEvidence=Evidence(declaration.IncidentEvidenceSha256);Link(incident,incidentEvidence);
        var causeEvidence=Evidence(declaration.CauseHypothesisSha256);Link(cause,causeEvidence,basis:"INFERENCE");
        Link(cause,incidentEvidence,basis:"INFERENCE");
        var actionEvidence=Evidence(declaration.CorrectiveActionSha256);Link(action,actionEvidence);
        Link(action,causeEvidence,basis:"INFERENCE");
        var testEvidence=Evidence(declaration.TestResultSha256);Link(test,testEvidence,"PRODUCED");
        var reviewEvidence=Evidence(declaration.ReviewEvidenceSha256);Link(review,reviewEvidence);
        Link(review,testEvidence);
        // Cross-reference the test's declared outcome through the corrective
        // action, retaining typed graph semantics rather than inventing edges.
        Link(action,testEvidence,basis:"INFERENCE");

        var positive=HasCandidate(declaration);
        if(positive)
        {
            var lesson="lesson-"+id;nodes.Add(new(lesson,"DECISION"));
            Link(lesson,Evidence(declaration.LessonEvidenceSha256!),basis:"INFERENCE");
            Link(lesson,reviewEvidence,basis:"INFERENCE");
            Link(lesson,testEvidence,basis:"INFERENCE");
        }
        // Recorder/reviewer IDs remain sealed in the declaration, not returned
        // by the projected envelope. The origin digest is a declared receipt.
        var envelope=RacBrainKnowledgeGraph.Seal(new(scope,"technical-incident-"+id,"EVENT",incident,
            canonical.ReceiptSha256,declaration.ReviewedUtc,declaration.ExpiresUtc,nodes,relations));
        return new(positive?"DECLARED_LEARNING_CANDIDATE":"DECLARED_NEGATIVE_OR_REJECTED_RESULT",
            canonical.ReceiptSha256,envelope,positive);
    }

    private static bool HasCandidate(Declaration d)=>d.TestOutcome=="PASSED"&&d.ReviewDisposition=="REVIEWED";
    private static bool ValidScope(RacBrainScope? scope)=>scope is not null&&scope.Kind=="DEPARTMENT"&&
        scope.Id is {Length:>0 and <=100}&&char.IsAsciiLetterOrDigit(scope.Id[0])&&
        scope.Id.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static bool ValidCommit(string? value)=>value is {Length:40}&&value.Any(c=>c!='0')&&
        value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static bool ValidDigest(string? value)=>value is {Length:64}&&value.Any(c=>c!='0')&&
        value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
}