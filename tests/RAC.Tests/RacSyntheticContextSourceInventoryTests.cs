using RAC.Application;
using static RAC.Application.RacSyntheticContextSourceInventory;
namespace RAC.Tests;
public sealed class RacSyntheticContextSourceInventoryTests
{
    private static readonly DateOnly AsOf=new(2026,1,31);
    private static readonly Source A=new("demo-a",Category.Political,"demo-publisher-a",new(2026,1,1),new(2026,1,3),new string('A',64));
    private static readonly Source B=A with{Id="demo-b",Category=Category.Geopolitical};
    private static readonly Source C=A with{Id="demo-c",Category=Category.Regulatory};
    private static Report Run(params Source[] rows)=>Inspect("SYNTHETIC_ONLY",AsOf,rows);
    [Fact]
    public void Reports_declared_category_coverage_without_authenticating_sources()
    {
        var r=Run(A,B,C);
        Assert.True(r.CoverageComplete);Assert.Equal(3,r.Categories.Count);
        Assert.All(r.Categories,g=>Assert.Equal(1,g.SourceCount));
        Assert.False(r.AuthenticityVerified);Assert.False(r.RiskAssessed);
    }
    [Fact]
    public void Missing_category_is_explicit()
    {
        var r=Run(A);Assert.False(r.CoverageComplete);
        var g=Assert.Single(r.Categories,x=>x.Category==Category.Regulatory);Assert.Equal(0,g.SourceCount);
    }
    [Fact]
    public void Missing_content_digest_does_not_count_as_declaration_complete()
    {
        var r=Run(A,B,C with{ContentSha256=null});
        Assert.False(r.CoverageComplete);
        var g=Assert.Single(r.Categories,x=>x.Category==Category.Regulatory);
        Assert.Equal(1,g.SourceCount);Assert.Equal(0,g.WithDeclaredDigest);
    }
    [Fact]
    public void Dates_and_provenance_are_preserved_and_digest_is_order_independent()
    {
        var r=Run(A,B,C);Assert.Equal(r.EvidenceSha256,Run(C,B,A).EvidenceSha256);
        Assert.Equal(A,r.Sources[0]);
        Assert.NotEqual(r.EvidenceSha256,Run(A with{PublisherId="demo-other"},B,C).EvidenceSha256);
    }
    [Fact]
    public void Rejects_live_mode_duplicate_ids_invalid_dates_and_digests()
    {
        Assert.Throws<ArgumentException>(()=>Inspect("LIVE",AsOf,[A]));
        Assert.Throws<ArgumentException>(()=>Run(A,A));
        Assert.Throws<ArgumentException>(()=>Run(A with{PublisherId="real-publisher"}));
        Assert.Throws<ArgumentException>(()=>Run(A with{PublishedOn=AsOf.AddDays(1)}));
        Assert.Throws<ArgumentException>(()=>Run(A with{ObservedOn=AsOf.AddDays(1)}));
        Assert.Throws<ArgumentException>(()=>Run(A with{ContentSha256="invalid"}));
    }
}
