using RAC.Application;
using static RAC.Application.RacPromptCacheReceipt;

namespace RAC.Tests;

public sealed class RacPromptCacheReceiptTests
{
    private static readonly DateTimeOffset Frozen=DateTimeOffset.Parse("2026-12-22T10:00:00Z");
    private static string D(char c)=>new(c,64);
    private static Context ContextA()=>new(
        new RacPromptClaimReview.Manifest("fixture-summary","v2",D('A'),"fixture-model",D('B'),"fixture-author",
            Frozen,Frozen.AddHours(1),[new("fixture-source",D('C'),Frozen.AddMinutes(-5)),
                new("fixture-source-two",D('D'),Frozen.AddMinutes(-4))]),
        D('E'),D('F'),D('1'),D('2'),TimeSpan.FromMinutes(20));
    private static Receipt ReceiptA(Context c)=>new(CreateContextHash(c),D('3'),D('4'),
        Frozen.AddMinutes(5),Frozen.AddMinutes(25));
    private static Assessment InspectAt(Context context,Receipt? receipt,DateTimeOffset? at=null,
        string? output=null,string? review=null)=>
        Inspect(context,receipt,output??D('3'),review??D('4'),at??Frozen.AddMinutes(10));

    [Fact]
    public void Matching_metadata_is_consultative_and_never_a_cache_hit_or_permission()
    {
        var c=ContextA();var r=ReceiptA(c);
        var result=InspectAt(c,r);
        Assert.Equal("DECLARED_CACHE_METADATA_MATCH",result.Status);
        Assert.True(result.MetadataMatch);
        Assert.Equal(CreateContextHash(c),result.ContextSha256);
        Assert.NotNull(result.ReceiptEvidenceSha256);
        AssertNoAuthority(result);
    }

    [Fact]
    public void Every_manifest_and_context_dimension_is_bound_and_no_stale_receipt_fallback_occurs()
    {
        var c=ContextA();var r=ReceiptA(c);
        var changes=new[]{
            c with{Manifest=c.Manifest with{TaskId="fixture-other"}},
            c with{Manifest=c.Manifest with{PromptVersion="v3"}},
            c with{Manifest=c.Manifest with{PromptSha256=D('5')}},
            c with{Manifest=c.Manifest with{ModelId="fixture-other-model"}},
            c with{Manifest=c.Manifest with{ModelSha256=D('5')}},
            c with{Manifest=c.Manifest with{AuthorId="fixture-other-author"}},
            c with{Manifest=c.Manifest with{WindowEndUtc=Frozen.AddHours(2)}},
            c with{Manifest=c.Manifest with{Sources=[c.Manifest.Sources[0] with{SourceSha256=D('5')},c.Manifest.Sources[1]]}},
            c with{PolicySha256=D('5')},c with{ConfigurationSha256=D('5')},
            c with{SchemaSha256=D('5')},c with{ScopeSha256=D('5')},
            c with{MaxAge=TimeSpan.FromMinutes(19)}
        };
        foreach(var changed in changes)
        {
            Assert.NotEqual(CreateContextHash(c),CreateContextHash(changed));
            AssertBlocked(InspectAt(changed,r),"CACHE_CONTEXT_MISMATCH");
        }
    }

    [Fact]
    public void Output_and_claim_review_require_exact_expected_digest()
    {
        var c=ContextA();var r=ReceiptA(c);
        AssertBlocked(InspectAt(c,r,output:D('5')),"CACHE_ARTIFACT_MISMATCH");
        AssertBlocked(InspectAt(c,r,review:D('5')),"CACHE_ARTIFACT_MISMATCH");
        AssertBlocked(InspectAt(c,r with{OutputSha256=D('5')}),"CACHE_ARTIFACT_MISMATCH");
        AssertBlocked(InspectAt(c,r with{ClaimReviewEvidenceSha256=D('5')}),"CACHE_ARTIFACT_MISMATCH");
    }

    [Fact]
    public void Missing_receipt_never_falls_back_and_malformed_receipt_is_blocked()
    {
        var c=ContextA();var r=ReceiptA(c);
        AssertBlocked(InspectAt(c,null),"CACHE_RECEIPT_MISSING");
        AssertBlocked(InspectAt(c,r with{ContextSha256="invalid"}),"CACHE_RECEIPT_INVALID");
        AssertBlocked(InspectAt(c,r with{OutputSha256=D('a')}),"CACHE_RECEIPT_INVALID");
        AssertBlocked(InspectAt(c,r with{ClaimReviewEvidenceSha256=null!}),"CACHE_RECEIPT_INVALID");
        AssertBlocked(InspectAt(c,r with{CreatedUtc=default}),"CACHE_RECEIPT_INVALID");
    }

    [Fact]
    public void Expiration_is_exclusive_and_before_creation_is_future()
    {
        var c=ContextA();var r=ReceiptA(c);
        AssertBlocked(InspectAt(c,r,Frozen.AddMinutes(4)),"CACHE_RECEIPT_NOT_CURRENT");
        Assert.True(InspectAt(c,r,r.CreatedUtc).MetadataMatch);
        Assert.True(InspectAt(c,r,r.ExpiresUtc.AddTicks(-1)).MetadataMatch);
        AssertBlocked(InspectAt(c,r,r.ExpiresUtc),"CACHE_RECEIPT_NOT_CURRENT");
        AssertBlocked(InspectAt(c,r,Frozen.AddHours(1)),"CACHE_RECEIPT_NOT_CURRENT");
    }

    [Fact]
    public void Receipt_expiry_must_equal_bounded_ttl_and_cannot_extend_frozen_window()
    {
        var c=ContextA();var r=ReceiptA(c);
        AssertBlocked(InspectAt(c,r with{CreatedUtc=Frozen,ExpiresUtc=Frozen.AddMinutes(20)}),"CACHE_RECEIPT_INVALID");
        AssertBlocked(InspectAt(c,r with{ExpiresUtc=r.ExpiresUtc.AddTicks(1)}),"CACHE_RECEIPT_INVALID");
        AssertBlocked(InspectAt(c,r with{ExpiresUtc=r.ExpiresUtc.AddTicks(-1)}),"CACHE_RECEIPT_INVALID");
        var nearEnd=r with{CreatedUtc=Frozen.AddMinutes(50),ExpiresUtc=Frozen.AddHours(1)};
        Assert.True(InspectAt(c,nearEnd,Frozen.AddMinutes(55)).MetadataMatch);
        AssertBlocked(InspectAt(c,nearEnd with{ExpiresUtc=Frozen.AddMinutes(70)},Frozen.AddMinutes(55)),"CACHE_RECEIPT_INVALID");
        AssertBlocked(InspectAt(c,nearEnd,Frozen.AddHours(1)),"CACHE_RECEIPT_NOT_CURRENT");
    }

    [Fact]
    public void Ttl_bound_and_metadata_context_require_canonical_inputs()
    {
        var c=ContextA();
        Assert.Throws<ArgumentException>(()=>CreateContextHash(c with{MaxAge=TimeSpan.Zero}));
        Assert.Throws<ArgumentException>(()=>CreateContextHash(c with{MaxAge=TimeSpan.FromDays(8)}));
        Assert.Throws<ArgumentException>(()=>CreateContextHash(c with{PolicySha256=D('a')}));
        Assert.Throws<ArgumentException>(()=>CreateContextHash(c with{ConfigurationSha256="invalid"}));
        Assert.Throws<ArgumentException>(()=>CreateContextHash(c with{SchemaSha256=null!}));
        Assert.Throws<ArgumentException>(()=>CreateContextHash(c with{ScopeSha256="invalid"}));
        Assert.Throws<ArgumentException>(()=>CreateContextHash(c with{Manifest=c.Manifest with{Sources=[]}}));
        Assert.Throws<ArgumentException>(()=>InspectAt(c,ReceiptA(c),default(DateTimeOffset)));
        Assert.Throws<ArgumentException>(()=>InspectAt(c,ReceiptA(c),output:"invalid"));
        Assert.Throws<ArgumentException>(()=>InspectAt(c,ReceiptA(c),review:"invalid"));
    }

    [Fact]
    public void Utc_offsets_and_source_order_are_canonical_but_receipt_metadata_changes_digest()
    {
        var c=ContextA();var r=ReceiptA(c);
        var baseline=InspectAt(c,r);
        var reordered=c with{Manifest=c.Manifest with{Sources=c.Manifest.Sources.Reverse().ToArray(),
            FrozenUtc=c.Manifest.FrozenUtc.ToOffset(TimeSpan.FromHours(-4)),
            WindowEndUtc=c.Manifest.WindowEndUtc.ToOffset(TimeSpan.FromHours(-4))}};
        var offset=r with{CreatedUtc=r.CreatedUtc.ToOffset(TimeSpan.FromHours(-4)),
            ExpiresUtc=r.ExpiresUtc.ToOffset(TimeSpan.FromHours(-4))};
        Assert.Equal(baseline.ContextSha256,CreateContextHash(reordered));
        Assert.Equal(baseline.ReceiptEvidenceSha256,InspectAt(reordered,offset,Frozen.AddMinutes(10).ToOffset(TimeSpan.FromHours(-4))).ReceiptEvidenceSha256);
        Assert.NotEqual(baseline.ReceiptEvidenceSha256,InspectAt(c,r with{OutputSha256=D('5')},output:D('5')).ReceiptEvidenceSha256);
        Assert.NotEqual(baseline.ReceiptEvidenceSha256,InspectAt(c,r with{ClaimReviewEvidenceSha256=D('5')},review:D('5')).ReceiptEvidenceSha256);
    }

    private static void AssertBlocked(Assessment result,string status)
    {
        Assert.Equal(status,result.Status);
        Assert.False(result.MetadataMatch);
        Assert.Null(result.ReceiptEvidenceSha256);
        AssertNoAuthority(result);
    }

    private static void AssertNoAuthority(Assessment result)
    {
        Assert.False(result.CacheHitVerified);
        Assert.False(result.CacheReuseAuthorized);
        Assert.False(result.ClaimReviewVerified);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.TradingAuthorized);
    }
}
