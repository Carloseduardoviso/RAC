using Audit=RAC.Application.RacSyntheticComplianceReferenceInventory;
namespace RAC.Tests;

public sealed class RacSyntheticComplianceReferenceInventoryTests
{
    private static readonly DateOnly Day=new(2026,12,1);
    private static Audit.Reference Item(Audit.Category category,int n=1)=>
        new(category,"demo-reference-"+n,1,Day.AddDays(-10),Day.AddDays(-3),new string('A',64));
    private static Audit.Report Run(params Audit.Reference[] items)=>Audit.Inspect("SYNTHETIC_ONLY",Day,items);

    [Fact]
    public void All_eight_documentary_categories_appear_without_legal_conclusions()
    {
        var r=Run(Item(Audit.Category.Securities),Item(Audit.Category.Privacy,2));
        Assert.Equal(8,r.Categories.Count);
        Assert.Equal(2,r.Categories.Count(x=>x.ReferencesAvailable==1));
        Assert.False(r.ComplianceVerified);
        Assert.False(r.LegalApplicabilityDetermined);
        Assert.False(r.TradingAuthorized);
    }

    [Fact]
    public void Future_publication_and_review_are_not_counted_as_available_reviewed_records()
    {
        var a=Item(Audit.Category.Exchange);
        var b=Item(Audit.Category.Exchange,2) with{PublishedOn=Day.AddDays(1),ReviewedOn=null};
        var c=Item(Audit.Category.Exchange,3) with{ReviewedOn=Day.AddDays(1)};
        var row=Run(a,b,c).Categories.Single(x=>x.Category==Audit.Category.Exchange);
        Assert.Equal(2,row.ReferencesAvailable);
        Assert.Equal(1,row.ReviewDeclared);
        Assert.Equal(1,row.FuturePublication);
    }

    [Fact]
    public void Missing_digest_and_missing_review_remain_explicit()
    {
        var row=Run(Item(Audit.Category.Licensing) with{Digest=null,ReviewedOn=null})
            .Categories.Single(x=>x.Category==Audit.Category.Licensing);
        Assert.Equal(1,row.ReferencesAvailable);
        Assert.Equal(0,row.WithDigest);
        Assert.Equal(0,row.ReviewDeclared);
    }

    [Fact]
    public void Versions_and_canonical_fingerprint_preserve_distinct_declarations()
    {
        var a=Item(Audit.Category.Banking);
        var b=a with{Version=2,Digest=new string('B',64)};
        var r=Run(a,b);
        Assert.Equal(2,r.Categories.Single(x=>x.Category==Audit.Category.Banking).ReferencesAvailable);
        Assert.Equal(r.EvidenceSha256,Run(b,a).EvidenceSha256);
        Assert.NotEqual(r.EvidenceSha256,Run(a,b with{Digest=new string('C',64)}).EvidenceSha256);
    }
    [Fact]
    public void Rejects_nonfictional_scope_duplicate_identity_and_bad_chronology()
    {
        var a=Item(Audit.Category.Tax);
        Assert.Throws<ArgumentException>(()=>Audit.Inspect("LIVE",Day,[a]));
        Assert.Throws<ArgumentException>(()=>Run(a,a));
        Assert.Throws<ArgumentException>(()=>Run(a with{ReferenceId="actual-rule"}));
        Assert.Throws<ArgumentException>(()=>Run(a with{ReviewedOn=a.PublishedOn.AddDays(-1)}));
        Assert.Throws<ArgumentException>(()=>Run(a with{Digest="bad"}));
    }
}
