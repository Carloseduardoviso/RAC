using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

// Structural review of declared claim evidence only. Does not verify semantic truth,
// actual response extraction, reviewer identity, source custody, or model execution.
public static class RacPromptClaimReview
{
    private const int MaximumSources=100;
    private const int MaximumClaims=100;
    private const int MaximumCitations=20;
    public sealed record Source(string SourceId,string SourceSha256,DateTimeOffset AvailableUtc);
    public sealed record Manifest(string TaskId,string PromptVersion,string PromptSha256,string ModelId,
        string ModelSha256,string AuthorId,DateTimeOffset FrozenUtc,DateTimeOffset WindowEndUtc,
        IReadOnlyList<Source> Sources);
    public sealed record Claim(string ClaimId,string ClaimSha256);
    public sealed record Response(string ManifestSha256,string ResponseSha256,DateTimeOffset ProducedUtc,
        IReadOnlyList<Claim> Claims);
    public sealed record Citation(string SourceId,string SourceSha256);
    public sealed record ClaimReview(string ClaimId,string ClaimSha256,string ManifestSha256,
        string ResponseSha256,string ReviewerId,DateTimeOffset ReviewedUtc,string Verdict,
        IReadOnlyList<Citation> Citations);
    public sealed record Assessment(string Status,IReadOnlyList<string> Reasons,string ManifestSha256,
        string? EvidenceSha256,int DeclaredClaims,int SupportedClaims)
    {
        public bool SemanticTruthVerified=>false;
        public bool CompleteResponseCoverageVerified=>false;
        public bool IndependentReviewVerified=>false;
        public bool ExecutionAuthorized=>false;
        public bool PromptActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static string CreateManifestHash(Manifest manifest)=>ManifestHash(Validate(manifest));

    public static Assessment Assess(Manifest manifest,Response response,IReadOnlyList<ClaimReview> reviews,
        DateTimeOffset assessedUtc)
    {
        var plan=Validate(manifest);
        var manifestHash=ManifestHash(plan);
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(reviews);
        Assessment Block(string reason,int count=0)=>new("ABSTAIN",Array.AsReadOnly(new[]{reason}),manifestHash,null,count,0);
        if(response.ManifestSha256!=manifestHash||!Digest(response.ResponseSha256))
            return Block("RESPONSE_MANIFEST_MISMATCH");
        if(assessedUtc==default||response.ProducedUtc<=plan.FrozenUtc||
            response.ProducedUtc>plan.WindowEndUtc||response.ProducedUtc>assessedUtc)
            return Block("RESPONSE_TIME_INVALID");
        if(response.Claims is null||response.Claims.Count is <1 or >MaximumClaims||
            reviews.Count is <1 or >MaximumClaims)
            return Block("CLAIM_OR_REVIEW_COUNT_INVALID");
        var claims=response.Claims.ToArray();
        var evidence=reviews.ToArray();
        if(claims.Length is <1 or >MaximumClaims||evidence.Length is <1 or >MaximumClaims||
            claims.Any(c=>c is null||!Id(c.ClaimId)||!Digest(c.ClaimSha256))||
            claims.Select(c=>c.ClaimId).Distinct(StringComparer.Ordinal).Count()!=claims.Length||
            claims.Select(c=>c.ClaimSha256).Distinct(StringComparer.Ordinal).Count()!=claims.Length)
            return Block("CLAIM_INVENTORY_INVALID");
        var claimMap=claims.ToDictionary(c=>c.ClaimId,StringComparer.Ordinal);
        var sourceMap=plan.Sources.ToDictionary(s=>s.SourceId,StringComparer.Ordinal);
        if(evidence.Any(r=>r is null||!Id(r.ClaimId))||
            evidence.Length!=claims.Length||
            evidence.Select(r=>r.ClaimId).Distinct(StringComparer.Ordinal).Count()!=evidence.Length||
            evidence.Any(r=>!claimMap.ContainsKey(r.ClaimId)))
            return Block("REVIEW_COVERAGE_INVALID",claims.Length);

        var reasons=new SortedSet<string>(StringComparer.Ordinal);
        var normalized=new List<ClaimReview>(evidence.Length);
        var supported=0;
        foreach(var row in evidence)
        {
            if(row.ClaimSha256!=claimMap[row.ClaimId].ClaimSha256||
                row.ResponseSha256!=response.ResponseSha256||row.ManifestSha256!=manifestHash)
                return Block("REVIEW_BINDING_MISMATCH",claims.Length);
            if(!Id(row.ReviewerId)||row.ReviewerId==plan.AuthorId||row.ReviewerId==plan.ModelId)
                return Block("REVIEWER_INVALID_OR_SELF_REVIEW",claims.Length);
            if(row.ReviewedUtc<response.ProducedUtc||row.ReviewedUtc>assessedUtc||
                row.ReviewedUtc>plan.WindowEndUtc)
                return Block("REVIEW_TIME_INVALID",claims.Length);
            if(row.Citations is null||row.Citations.Count is <1 or >MaximumCitations)
                return Block("CITATION_COUNT_INVALID",claims.Length);
            var citations=row.Citations.ToArray();
            if(citations.Length is <1 or >MaximumCitations||
                citations.Any(c=>c is null||!Id(c.SourceId)||!sourceMap.TryGetValue(c.SourceId,out var source)||
                    source.SourceSha256!=c.SourceSha256)||
                citations.Select(c=>c.SourceId).Distinct(StringComparer.Ordinal).Count()!=citations.Length)
                return Block("CITATION_NOT_BOUND_TO_FROZEN_SOURCE",claims.Length);
            switch(row.Verdict)
            {
                case "SUPPORTED":supported++;break;
                case "CONTRADICTED":reasons.Add("CONTRADICTED_CLAIM");break;
                case "UNSUPPORTED":reasons.Add("UNSUPPORTED_CLAIM");break;
                case "UNCERTAIN":reasons.Add("UNCERTAIN_CLAIM");break;
                default:return Block("UNKNOWN_REVIEW_VERDICT",claims.Length);
            }
            normalized.Add(row with{ReviewedUtc=row.ReviewedUtc.ToUniversalTime(),
                Citations=Array.AsReadOnly(citations.OrderBy(c=>c.SourceId,StringComparer.Ordinal).ToArray())});
        }
        var digest=Hash(new
        {
            Schema="RAC_PROMPT_CLAIM_REVIEW_V1",ManifestSha256=manifestHash,
            Response=response with{ProducedUtc=response.ProducedUtc.ToUniversalTime(),
                Claims=Array.AsReadOnly(claims.OrderBy(c=>c.ClaimId,StringComparer.Ordinal).ToArray())},
            Reviews=normalized.OrderBy(r=>r.ClaimId,StringComparer.Ordinal).ToArray(),
            AssessedUtc=assessedUtc.ToUniversalTime()
        });
        return new(reasons.Count==0?"DECLARED_SUPPORT_COMPLETE":"ABSTAIN",
            Array.AsReadOnly(reasons.ToArray()),manifestHash,digest,claims.Length,supported);
    }

    private static Manifest Validate(Manifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if(!Id(manifest.TaskId)||!Id(manifest.PromptVersion)||!Digest(manifest.PromptSha256)||
            !Id(manifest.ModelId)||!Digest(manifest.ModelSha256)||!Id(manifest.AuthorId)||
            manifest.AuthorId==manifest.ModelId||manifest.FrozenUtc==default||
            manifest.WindowEndUtc<=manifest.FrozenUtc||
            manifest.WindowEndUtc-manifest.FrozenUtc>TimeSpan.FromDays(7)||
            manifest.Sources is null||manifest.Sources.Count is <1 or >MaximumSources)
            throw new ArgumentException("Invalid declared prompt manifest.");
        var sources=manifest.Sources.ToArray();
        if(sources.Length is <1 or >MaximumSources||sources.Any(s=>s is null||!Id(s.SourceId)||
            !Digest(s.SourceSha256)||s.AvailableUtc==default||s.AvailableUtc>manifest.FrozenUtc)||
            sources.Select(s=>s.SourceId).Distinct(StringComparer.Ordinal).Count()!=sources.Length||
            sources.Select(s=>s.SourceSha256).Distinct(StringComparer.Ordinal).Count()!=sources.Length)
            throw new ArgumentException("Invalid or duplicate frozen source evidence.");
        return manifest with{FrozenUtc=manifest.FrozenUtc.ToUniversalTime(),
            WindowEndUtc=manifest.WindowEndUtc.ToUniversalTime(),
            Sources=Array.AsReadOnly(sources.OrderBy(s=>s.SourceId,StringComparer.Ordinal)
                .Select(s=>s with{AvailableUtc=s.AvailableUtc.ToUniversalTime()}).ToArray())};
    }

    private static string ManifestHash(Manifest manifest)=>Hash(new{Schema="RAC_PROMPT_MANIFEST_V1",Manifest=manifest});
    private static string Hash<T>(T item)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(item)));
    private static bool Id(string? value)=>value is {Length:>0 and <=96}&&value[0] is >= 'a' and <= 'z'&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static bool Digest(string? value)=>value is {Length:64}&&
        value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
}
