using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Consultative, synthetic metadata receipt for prompt cache validity.
/// Does not store, retrieve, authenticate or reuse an output or invoke a model.
/// Caller-supplied scope and artifact digests are declarations, not permissions.
/// </summary>
public static class RacPromptCacheReceipt
{
    public sealed record Context(RacPromptClaimReview.Manifest Manifest,string PolicySha256,
        string ConfigurationSha256,string SchemaSha256,string ScopeSha256,TimeSpan MaxAge);

    public sealed record Receipt(string ContextSha256,string OutputSha256,string ClaimReviewEvidenceSha256,
        DateTimeOffset CreatedUtc,DateTimeOffset ExpiresUtc);

    public sealed record Assessment(string Status,bool MetadataMatch,string ContextSha256,string? ReceiptEvidenceSha256)
    {
        public bool CacheHitVerified=>false;
        public bool CacheReuseAuthorized=>false;
        public bool ClaimReviewVerified=>false;
        public bool ExecutionAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static string CreateContextHash(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // Use the existing seven-day prompt manifest maximum as the synthetic
        // receipt bound; this is not an operational cache retention policy.
        if(!Digest(context.PolicySha256)||!Digest(context.ConfigurationSha256)||
            !Digest(context.SchemaSha256)||!Digest(context.ScopeSha256)||
            context.MaxAge<=TimeSpan.Zero||context.MaxAge>TimeSpan.FromDays(7))
            throw new ArgumentException("Invalid declared prompt cache context.");
        var manifestSha256=RacPromptClaimReview.CreateManifestHash(context.Manifest);
        return Hash(new
        {
            Schema="RAC_PROMPT_CACHE_CONTEXT_V1",ManifestSha256=manifestSha256,
            context.PolicySha256,context.ConfigurationSha256,context.SchemaSha256,
            context.ScopeSha256,MaxAgeTicks=context.MaxAge.Ticks
        });
    }

    public static Assessment Inspect(Context context,Receipt? receipt,string expectedOutputSha256,
        string expectedClaimReviewEvidenceSha256,DateTimeOffset assessedUtc)
    {
        var contextSha256=CreateContextHash(context);
        if(assessedUtc==default||!Digest(expectedOutputSha256)||!Digest(expectedClaimReviewEvidenceSha256))
            throw new ArgumentException("Invalid declared receipt evaluation context.");
        Assessment Block(string reason)=>new(reason,false,contextSha256,null);
        if(receipt is null)return Block("CACHE_RECEIPT_MISSING");
        if(!Digest(receipt.ContextSha256)||!Digest(receipt.OutputSha256)||
            !Digest(receipt.ClaimReviewEvidenceSha256)||
            receipt.CreatedUtc==default||receipt.ExpiresUtc==default)
            return Block("CACHE_RECEIPT_INVALID");
        if(receipt.ContextSha256!=contextSha256)return Block("CACHE_CONTEXT_MISMATCH");
        if(receipt.OutputSha256!=expectedOutputSha256||
            receipt.ClaimReviewEvidenceSha256!=expectedClaimReviewEvidenceSha256)
            return Block("CACHE_ARTIFACT_MISMATCH");

        var created=receipt.CreatedUtc.ToUniversalTime();
        var expires=receipt.ExpiresUtc.ToUniversalTime();
        var frozen=context.Manifest.FrozenUtc.ToUniversalTime();
        var windowEnd=context.Manifest.WindowEndUtc.ToUniversalTime();
        assessedUtc=assessedUtc.ToUniversalTime();
        if(created<=frozen||created>=windowEnd)
            return Block("CACHE_RECEIPT_INVALID");
        // Compare duration before addition, so even near DateTimeOffset.MaxValue
        // the computed expiry cannot overflow or extend beyond the frozen window.
        var remaining=windowEnd-created;
        var expectedExpiry=context.MaxAge>=remaining?windowEnd:created+context.MaxAge;
        if(expires!=expectedExpiry)return Block("CACHE_RECEIPT_INVALID");
        if(assessedUtc<created||assessedUtc>=expires)
            return Block("CACHE_RECEIPT_NOT_CURRENT");

        var evidence=Hash(new
        {
            Schema="RAC_PROMPT_CACHE_RECEIPT_V1",ContextSha256=contextSha256,
            receipt.OutputSha256,receipt.ClaimReviewEvidenceSha256,
            CreatedUtc=created,ExpiresUtc=expires,AssessedUtc=assessedUtc
        });
        return new("DECLARED_CACHE_METADATA_MATCH",true,contextSha256,evidence);
    }

    private static bool Digest(string? value)=>value is {Length:64}&&
        value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string Hash<T>(T item)=>Convert.ToHexString(
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(item)));
}
