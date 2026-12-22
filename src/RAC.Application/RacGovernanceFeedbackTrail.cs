using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Versioned declarations of human feedback about an immutable subject revision.
/// A declared author, hash-chain head or audit reference is NOT authentication,
/// evidence custody, policy approval or delegated authority.
/// No writing, executing or interpreting feedback as policy.
/// </summary>
public static class RacGovernanceFeedbackTrail
{
    private const int MaxEntries=1000;
    public sealed record Subject(string Kind,string Id,int Version,string ArtifactSha256);
    public sealed record Author(Guid AuthorId,string Role);
    public sealed record Entry(Guid ThreadId,int Version,string SubjectSha256,Guid AuthorId,string AuthorRole,
        string Action,string FeedbackArtifactSha256,DateTimeOffset RecordedUtc,string? PreviousSha256,string EntrySha256);
    public sealed record Anchor(Guid ThreadId,string SubjectSha256,int Count,string HeadSha256,
        DateTimeOffset CapturedUtc,string EvidenceSha256);
    public sealed record AuditDeclaration(Guid ReviewerId,string Role,string ReviewedHeadSha256,
        string AnchorEvidenceSha256,string EvidenceSha256,DateTimeOffset ReviewedUtc);
    public sealed record Result(string Status,bool CurrentFeedbackActive,int InspectedVersions,string? HeadSha256)
    {
        public bool FeedbackAuthenticated=>false;
        public bool IndependentAuditAuthenticated=>false;
        public bool PolicyChangeAuthorized=>false;
        public bool DecisionAuthorized=>false;
        public bool PrivilegeChangeAuthorized=>false;
        public bool TradingAuthorized=>false;
        public bool DeploymentAuthorized=>false;
    }

    public static string SubjectDigest(Subject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if(subject.Kind is not ("POLICY" or "DECISION" or "PROCESS") || !CanonicalId(subject.Id) ||
            subject.Version<=0 || !Digest(subject.ArtifactSha256))
            throw new ArgumentException("Invalid feedback subject.",nameof(subject));
        return Hash(new {Schema="RAC_GOVERNANCE_FEEDBACK_SUBJECT_V1",subject.Kind,subject.Id,subject.Version,subject.ArtifactSha256});
    }

    public static Entry Start(Guid threadId,Subject subject,Author author,string feedbackArtifactSha256,DateTimeOffset recordedUtc)
    {
        var subjectSha=SubjectDigest(subject);
        if(threadId==Guid.Empty || !ValidAuthor(author) || !Digest(feedbackArtifactSha256) ||
            feedbackArtifactSha256==subject.ArtifactSha256 || recordedUtc==default)
            throw new ArgumentException("Invalid initial feedback declaration.");
        var entry=new Entry(threadId,1,subjectSha,author.AuthorId,author.Role,"COMMENT",
            feedbackArtifactSha256,recordedUtc.ToUniversalTime(),null,"");
        return entry with {EntrySha256=EntryDigest(entry)};
    }

    // Caller must use a trusted compare-and-append storage operation in a future
    // integration. The head comparison below validates a declaration only.
    public static Entry Append(Subject subject,Author author,IReadOnlyList<Entry> trail,string expectedHeadSha256,
        string action,string feedbackArtifactSha256,DateTimeOffset recordedUtc)
    {
        var subjectSha=SubjectDigest(subject);
        if(trail is null || trail.Count is <1 or >=MaxEntries || trail[0] is null ||
            !ValidAuthor(author) || action is not ("CORRECTION" or "WITHDRAWAL") ||
            !Digest(feedbackArtifactSha256) || feedbackArtifactSha256==subject.ArtifactSha256 ||
            ValidateTrail(subjectSha,subject.ArtifactSha256,trail[0].ThreadId,trail,recordedUtc)!="VALID")
            throw new InvalidOperationException("Invalid feedback revision.");
        var prior=trail[^1];
        if(prior.Action=="WITHDRAWAL" || prior.EntrySha256!=expectedHeadSha256 ||
            prior.AuthorId!=author.AuthorId || prior.AuthorRole!=author.Role ||
            recordedUtc<=prior.RecordedUtc || trail.Any(x=>x.FeedbackArtifactSha256==feedbackArtifactSha256))
            throw new InvalidOperationException("Feedback revision cannot replace the head, author or closed thread.");
        var entry=new Entry(prior.ThreadId,prior.Version+1,subjectSha,author.AuthorId,author.Role,action,
            feedbackArtifactSha256,recordedUtc.ToUniversalTime(),prior.EntrySha256,"");
        return entry with {EntrySha256=EntryDigest(entry)};
    }

    public static Result Inspect(Subject currentSubject,Guid threadId,IReadOnlyList<Entry> trail,Anchor? anchor,
        AuditDeclaration? audit,DateTimeOffset now)
    {
        static Result Block(string status)=>new(status,false,0,null);
        string subjectSha;
        try{subjectSha=SubjectDigest(currentSubject);}
        catch(ArgumentException){return Block("SUBJECT_VERSION_MISMATCH");}
        var state=ValidateTrail(subjectSha,currentSubject.ArtifactSha256,threadId,trail,now);
        if(state!="VALID")return Block(state);
        var head=trail[^1];
        var artifacts=trail.Select(x=>x.FeedbackArtifactSha256).Append(currentSubject.ArtifactSha256).ToHashSet(StringComparer.Ordinal);
        if(anchor is null || anchor.ThreadId!=threadId || anchor.SubjectSha256!=subjectSha || anchor.Count!=trail.Count ||
            anchor.HeadSha256!=head.EntrySha256 || !Digest(anchor.EvidenceSha256) || artifacts.Contains(anchor.EvidenceSha256) ||
            anchor.CapturedUtc<head.RecordedUtc || anchor.CapturedUtc>now)
            return Block("ANCHOR_REQUIRED");
        if(audit is null || audit.ReviewerId==Guid.Empty || audit.ReviewerId==head.AuthorId || audit.Role!="AUDITOR" ||
            audit.ReviewedHeadSha256!=anchor.HeadSha256 || audit.AnchorEvidenceSha256!=anchor.EvidenceSha256 ||
            !Digest(audit.EvidenceSha256) || audit.EvidenceSha256==anchor.EvidenceSha256 || artifacts.Contains(audit.EvidenceSha256) ||
            audit.ReviewedUtc<anchor.CapturedUtc || audit.ReviewedUtc>now)
            return Block("INDEPENDENT_AUDIT_REQUIRED");
        return new("DECLARED_AUDIT_REVIEW_REQUIRED",head.Action!="WITHDRAWAL",trail.Count,head.EntrySha256);
    }

    private static string ValidateTrail(string subjectSha,string subjectArtifact,Guid threadId,IReadOnlyList<Entry>? trail,DateTimeOffset now)
    {
        if(threadId==Guid.Empty || trail is null || trail.Count is <1 or >MaxEntries || trail.Any(x=>x is null))
            return "TRAIL_INVALID";
        if(trail.Any(x=>x.SubjectSha256!=subjectSha))return "SUBJECT_VERSION_MISMATCH";
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var first=trail[0];
        if(!ValidAuthor(new Author(first.AuthorId,first.AuthorRole)))return "TRAIL_INVALID";
        Entry? previous=null;
        for(var i=0;i<trail.Count;i++)
        {
            var x=trail[i];
            if(x.ThreadId!=threadId || x.Version!=i+1 || x.AuthorId!=first.AuthorId || x.AuthorRole!=first.AuthorRole ||
                !Digest(x.FeedbackArtifactSha256) || x.FeedbackArtifactSha256==subjectArtifact || !seen.Add(x.FeedbackArtifactSha256) ||
                x.RecordedUtc==default || x.RecordedUtc>now || x.PreviousSha256!=previous?.EntrySha256 ||
                (i==0 ? x.Action!="COMMENT" : x.Action is not ("CORRECTION" or "WITHDRAWAL")) ||
                (previous is not null && (previous.Action=="WITHDRAWAL" || x.RecordedUtc<=previous.RecordedUtc)) ||
                !Digest(x.EntrySha256) || x.EntrySha256!=EntryDigest(x))
                return "TRAIL_INVALID";
            previous=x;
        }
        return "VALID";
    }

    private static bool ValidAuthor(Author? author)=>author is not null && author.AuthorId!=Guid.Empty &&
        author.Role is "OWNER" or "HUMAN_REVIEWER" or "AUDITOR";
    private static bool CanonicalId(string? id)=>id is {Length:>0 and <=80} &&
        id[0] is >= 'a' and <= 'z' && id.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static bool Digest(string? value)=>value is {Length:64} && value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string EntryDigest(Entry e)=>Hash(new {Schema="RAC_GOVERNANCE_FEEDBACK_ENTRY_V1",e.ThreadId,e.Version,
        e.SubjectSha256,e.AuthorId,e.AuthorRole,e.Action,e.FeedbackArtifactSha256,RecordedUtc=e.RecordedUtc.ToUniversalTime(),e.PreviousSha256});
    private static string Hash(object value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
