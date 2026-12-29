using RAC.Application;
using static RAC.Application.RacSyntheticEconomicMatrix;
namespace RAC.Tests;

public sealed class RacSyntheticEconomicMatrixTests
{
    private static readonly DateTimeOffset Now=new(2027,1,7,0,0,0,TimeSpan.Zero);
    private static readonly TimeSpan Day=TimeSpan.FromDays(1);
    private static Entry Series(string id,string region,string kind,string category,decimal[] changes,char digest)=>
        new(region,kind,new RacCorrelationIntelligence.Series(id,category,"BRL","daily-simple",new string(digest,64),
            changes.Select((value,index)=>{
                var end=Now.AddDays(index-changes.Length);
                return new RacCorrelationIntelligence.Observation(end,end.AddMinutes(30),value);
            }).ToArray()));

    private static Entry[] Fixture()=>[
        Series("demo-country","demo-north","COUNTRY","FACTOR",[-.03m,-.02m,0,.01m,.02m,.03m],'A'),
        Series("demo-currency","demo-south","CURRENCY","CURRENCY",[-.03m,-.02m,0,.01m,.02m,.03m],'B'),
        Series("demo-commodity","demo-global","COMMODITY","ASSET",[.03m,.02m,0,-.01m,-.02m,-.03m],'C'),
        Series("demo-sector","demo-north","SECTOR","SECTOR",[.01m,.01m,.01m,.01m,.01m,.01m],'D')];
    private static Report Run(Entry[] entries)=>Analyze("SYNTHETIC_ONLY",entries,Day,5,-.02m,Now,Day);

    [Fact]
    public void All_distinct_pairs_are_reported_with_regions_kinds_samples_and_variation()
    {
        var r=Run(Fixture());
        Assert.Equal(6,r.Pairs.Count);
        var aligned=Assert.Single(r.Pairs,x=>x.FirstId=="demo-country"&&x.SecondId=="demo-currency");
        Assert.Equal("demo-north",aligned.FirstRegion);
        Assert.Equal("CURRENCY",aligned.SecondKind);
        Assert.Equal(1d,aligned.LatestPearson!.Value,9);
        Assert.Equal(1d,aligned.MinimumPearson!.Value,9);
        Assert.Equal(1d,aligned.MaximumPearson!.Value,9);
        Assert.Equal(2,aligned.DefinedWindows);
        Assert.Equal(2,aligned.TotalWindows);
        Assert.Equal(5,aligned.LatestSampleSize);
        var inverse=Assert.Single(r.Pairs,x=>x.FirstId=="demo-commodity"&&x.SecondId=="demo-country");
        Assert.Equal(-1d,inverse.LatestPearson!.Value,9);
        Assert.False(r.CausalityEstablished);
        Assert.False(r.IndependentDataVerified);
        Assert.False(r.TradingAuthorized);
        Assert.False(r.RecommendationProvided);
    }

    [Fact]
    public void Constant_series_is_undefined_not_zero_and_remains_in_matrix()
    {
        var pair=Assert.Single(Run(Fixture()).Pairs,x=>x.FirstId=="demo-country"&&x.SecondId=="demo-sector");
        Assert.Null(pair.LatestPearson);
        Assert.Null(pair.MinimumPearson);
        Assert.Null(pair.MaximumPearson);
        Assert.Equal(0,pair.DefinedWindows);
        Assert.Equal(2,pair.TotalWindows);
        Assert.Equal("INSUFFICIENT_VARIATION",pair.Status);
    }

    [Fact]
    public void Canonical_order_preserves_digest_but_region_and_values_are_bound()
    {
        var entries=Fixture();
        var r=Run(entries);
        Assert.Equal(r.EvidenceSha256,Run(entries.Reverse().ToArray()).EvidenceSha256);
        entries[0]=entries[0] with{Region="demo-other"};
        Assert.NotEqual(r.EvidenceSha256,Run(entries).EvidenceSha256);
    }

    [Fact]
    public void Missing_categories_duplicate_identity_and_nonfictional_labels_are_rejected()
    {
        var rows=Fixture();
        Assert.Throws<ArgumentException>(()=>Run(rows[..3]));
        Assert.Throws<ArgumentException>(()=>Run([..rows,rows[0]]));
        Assert.Throws<ArgumentException>(()=>Run([rows[0] with{Region="actual-region"},..rows[1..]]));
        Assert.Throws<ArgumentException>(()=>Analyze("LIVE",rows,Day,5,-.02m,Now,Day));
        Assert.Throws<ArgumentException>(()=>Run([rows[0] with{Kind="COMMODITY"},..rows[1..]]));
    }

    [Fact]
    public void Mixed_currency_unavailable_or_unaligned_series_refuse_the_whole_matrix()
    {
        var rows=Fixture();
        var a=rows[0];
        Assert.Throws<ArgumentException>(()=>Run([a with{Series=a.Series with{Currency="USD"}},..rows[1..]]));
        var observations=a.Series.Observations.ToArray();
        observations[0]=observations[0] with{PublishedUtc=Now.AddDays(1)};
        Assert.Throws<ArgumentException>(()=>Run([a with{Series=a.Series with{Observations=observations}},..rows[1..]]));
        Assert.Throws<ArgumentException>(()=>Run([a with{Series=a.Series with{Observations=a.Series.Observations.Skip(1).ToArray()}},..rows[1..]]));
    }
}
