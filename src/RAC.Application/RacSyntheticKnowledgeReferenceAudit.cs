using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Read-only structural inspection of explicitly supplied fictional document references.
/// Does not read memory, retrieve content, authenticate reviewers or measure causal influence.
/// </summary>
public static class RacSyntheticKnowledgeReferenceAudit
{
    public sealed record Source(string Id,int Version,DateOnly PublishedOn,string ContentSha256);
    public sealed record Review(string Id,string SourceId,int SourceVersion,DateOnly ReviewedOn,string Status);
    public sealed record Reference(string Id,string ReviewId,DateOnly RecordedOn,string Kind);
    public sealed record Row(string ReferenceId,string Kind,string ReviewId,string? SourceId,int? SourceVersion,
        IReadOnlyList<string> Findings)
    {
        public bool Consistent=>Findings.Count==0;
    }
    public sealed record Report(IReadOnlyList<Row> Rows,string EvidenceSha256)
    {
        public bool IndependentValidationVerified=>false;
        public bool KnowledgeRetrieved=>false;
        public bool InfluenceVerified=>false;
        public bool ExecutionAuthorized=>false;
    }

    public static Report Inspect(string mode,DateOnly asOf,IReadOnlyList<Source> sources,
        IReadOnlyList<Review> reviews,IReadOnlyList<Reference> references)
    {
        if(mode!="SYNTHETIC_ONLY"||asOf==default||sources is null||reviews is null||references is null||
           sources.Count>1000||reviews.Count>1000||references.Count is <1 or >1000)
            throw new ArgumentException("Bounded fictional declarations required.");
        var ss=sources.ToArray();
        var rr=reviews.ToArray();
        var refs=references.ToArray();
        if(ss.Any(s=>s is null||!DemoId(s.Id)||s.Version is <1 or >1000000||s.PublishedOn==default||!Digest(s.ContentSha256))||
           rr.Any(r=>r is null||!DemoId(r.Id)||!DemoId(r.SourceId)||r.SourceVersion is <1 or >1000000||
              r.ReviewedOn==default||r.Status is not ("ACCEPTED_DECLARATION" or "REJECTED_DECLARATION" or "PENDING_DECLARATION"))||
           refs.Any(r=>r is null||!DemoId(r.Id)||!DemoId(r.ReviewId)||r.RecordedOn==default||
              r.Kind is not ("DECISION_REFERENCE" or "SUMMARY_REFERENCE"))||
           ss.Select(s=>(s.Id,s.Version)).Distinct().Count()!=ss.Length||
           rr.Select(r=>r.Id).Distinct(StringComparer.Ordinal).Count()!=rr.Length||
           refs.Select(r=>r.Id).Distinct(StringComparer.Ordinal).Count()!=refs.Length)
            throw new ArgumentException("Invalid or duplicate fictional reference.");
        ss=ss.OrderBy(s=>s.Id,StringComparer.Ordinal).ThenBy(s=>s.Version).ToArray();
        rr=rr.OrderBy(r=>r.Id,StringComparer.Ordinal).ToArray();
        refs=refs.OrderBy(r=>r.Id,StringComparer.Ordinal).ToArray();
        var bySource=ss.ToDictionary(s=>(s.Id,s.Version));
        var byReview=rr.ToDictionary(r=>r.Id,StringComparer.Ordinal);
        var rows=new List<Row>(refs.Length);
        foreach(var reference in refs)
        {
            var findings=new SortedSet<string>(StringComparer.Ordinal);
            if(reference.RecordedOn>asOf) findings.Add("REFERENCE_AFTER_AS_OF");
            if(!byReview.TryGetValue(reference.ReviewId,out var review))
            {
                findings.Add("REVIEW_MISSING");
                rows.Add(new(reference.Id,reference.Kind,reference.ReviewId,null,null,
                    Array.AsReadOnly(findings.ToArray())));
                continue;
            }
            if(review.Status!="ACCEPTED_DECLARATION") findings.Add("REVIEW_NOT_ACCEPTED");
            if(review.ReviewedOn>asOf) findings.Add("REVIEW_AFTER_AS_OF");
            if(review.ReviewedOn>reference.RecordedOn) findings.Add("CHRONOLOGY_INVALID");
            if(!bySource.TryGetValue((review.SourceId,review.SourceVersion),out var source))
                findings.Add("SOURCE_VERSION_MISSING");
            else
            {
                if(source.PublishedOn>asOf) findings.Add("SOURCE_AFTER_AS_OF");
                if(source.PublishedOn>review.ReviewedOn) findings.Add("CHRONOLOGY_INVALID");
            }
            rows.Add(new(reference.Id,reference.Kind,reference.ReviewId,review.SourceId,review.SourceVersion,
                Array.AsReadOnly(findings.ToArray())));
        }
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_KNOWLEDGE_REFERENCE_AUDIT_V1",AsOf=asOf,Sources=ss,Reviews=rr,References=refs})));
        return new(Array.AsReadOnly(rows.ToArray()),digest);
    }

    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
    private static bool Digest(string? s)=>s is {Length:64}&&s.Any(c=>c!='0')&&
        s.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
}
