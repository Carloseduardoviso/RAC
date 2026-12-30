using Report=RAC.Application.RacSyntheticHistoricalGroupSummary;
namespace RAC.Tests;

public sealed class RacSyntheticHistoricalGroupSummaryTests
{
    private static readonly DateOnly Day=new(2026,12,1);
    private static Report.Group Group(string id,string partition,long capital,long exposure,long costs,decimal[] samples)=>
        new(id,1,partition,"BRL",capital,exposure,costs,
            samples.Select((x,i)=>new Report.Sample(Day.AddDays(i),x)).ToArray());
    private static readonly Report.Group A=Group("demo-a","demo-part-a",1000,700,40,[-.04m,-.02m,0,.02m,.04m]);
    private static readonly Report.Group B=Group("demo-b","demo-part-b",2000,900,50,[.04m,.02m,0,-.02m,-.04m]);
    private static Report.Result Summarize(params Report.Group[] groups)=>Report.Summarize("SYNTHETIC_ONLY",Day.AddDays(4),groups);

    [Fact]
    public void Reports_declared_totals_and_observed_correlation_without_choosing_groups()
    {
        var r=Summarize(A,B);
        Assert.Equal(3000,r.DeclaredCapitalMinor);
        Assert.Equal(1600,r.DeclaredExposureMinor);
        Assert.Equal(90,r.DeclaredCostsMinor);
        Assert.Equal(2,r.Groups.Count);
        Assert.Equal(-1d,Assert.Single(r.Correlations).Pearson!.Value,8);
        Assert.False(r.OptimizationPerformed);
        Assert.False(r.RecommendationProvided);
        Assert.False(r.TradingAuthorized);
        Assert.False(r.IndependentDataVerified);
    }

    [Fact]
    public void Flat_series_reports_undefined_correlation_not_zero()
    {
        var flat=B with{Samples=B.Samples.Select(s=>s with{Value=0m}).ToArray()};
        Assert.Null(Assert.Single(Summarize(A,flat).Correlations).Pearson);
    }

    [Fact]
    public void Rejects_repeated_partitions_or_identity_to_prevent_declared_double_count()
    {
        Assert.Throws<ArgumentException>(()=>Summarize(A,A));
        Assert.Throws<ArgumentException>(()=>Summarize(A,B with{PartitionId=A.PartitionId}));
        Assert.Throws<ArgumentException>(()=>Summarize(A,B with{Id=A.Id}));
    }

    [Fact]
    public void Rejects_mixed_currency_nonfictional_ids_and_invalid_values()
    {
        Assert.Throws<ArgumentException>(()=>Summarize(A,B with{Currency="USD"}));
        Assert.Throws<ArgumentException>(()=>Summarize(A,B with{Id="actual"}));
        Assert.Throws<ArgumentException>(()=>Summarize(A,B with{CostsMinor=-1}));
        Assert.Throws<ArgumentException>(()=>Report.Summarize("LIVE",Day.AddDays(4),[A,B]));
    }

    [Fact]
    public void Rejects_incomplete_or_unaligned_historical_samples()
    {
        Assert.Throws<ArgumentException>(()=>Summarize(A,B with{Samples=B.Samples.Take(4).ToArray()}));
        Assert.Throws<ArgumentException>(()=>Summarize(A,B with{Samples=B.Samples.Select(x=>x with{Date=x.Date.AddDays(1)}).ToArray()}));
        var duplicated=B.Samples.ToArray();duplicated[2]=duplicated[1];
        Assert.Throws<ArgumentException>(()=>Summarize(A,B with{Samples=duplicated}));
    }

    [Fact]
    public void Canonical_fingerprint_binds_versions_and_values_without_order_dependence()
    {
        var a=Summarize(A,B);
        var b=Summarize(B with{Samples=B.Samples.Reverse().ToArray()},A);
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,Summarize(A,B with{Version=2}).EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,Summarize(A,B with{CostsMinor=51}).EvidenceSha256);
    }
}
