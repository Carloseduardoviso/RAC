using RAC.Application;

namespace RAC.Tests;

public sealed class RacCorrelationIntelligenceTests
{
    private static readonly DateTimeOffset Now=DateTimeOffset.Parse("2026-12-22T13:00:00Z");
    private static readonly TimeSpan Day=TimeSpan.FromDays(1);
    private static RacCorrelationIntelligence.Series Series(string id,decimal[] returns,string currency="BRL",string basis="daily-simple-net")
        =>new(id,"ASSET",currency,basis,new string(id=="asset-a"?'A':'B',64),returns.Select((value,index)=>{
            var end=Now.AddDays(index-returns.Length+1).AddHours(-1);
            return new RacCorrelationIntelligence.Observation(end,end.AddMinutes(15),value);
        }).ToArray());
    private static RacCorrelationIntelligence.Result Analyze(RacCorrelationIntelligence.Series a,RacCorrelationIntelligence.Series b,
        int window=5)=>RacCorrelationIntelligence.Analyze(a,b,Day,window,-.02m,Now,TimeSpan.FromDays(2));

    [Fact]
    public void Descriptive_pearson_detects_matching_and_inverse_series_without_authority()
    {
        decimal[] returns=[-.04m,-.02m,0,.02m,.04m];
        var a=Series("asset-a",returns);
        var aligned=Analyze(a,Series("asset-b",returns));
        var inverse=Analyze(a,Series("asset-b",returns.Select(x=>-x).ToArray()));
        Assert.Equal(1d,Assert.Single(aligned.Windows).Pearson!.Value,8);
        Assert.Equal(-1d,Assert.Single(inverse.Windows).Pearson!.Value,8);
        Assert.False(aligned.CausalityEstablished);
        Assert.False(aligned.IndependentDataVerified);
        Assert.False(aligned.AllocationAuthorized);
        Assert.False(aligned.RiskChangeAuthorized);
        Assert.False(aligned.TradingAuthorized);
    }

    [Fact]
    public void Rolling_windows_preserve_aligned_periods_and_descriptive_tail_counts()
    {
        var a=Series("asset-a",[-.04m,-.03m,.01m,.02m,-.025m,.03m]);
        var b=Series("asset-b",[-.04m,.01m,-.03m,.02m,-.025m,.03m]);
        var result=Analyze(a,b);
        Assert.Equal(2,result.Windows.Count);
        var w=result.Windows[0];
        Assert.Equal(a.Observations[0].PeriodEndUtc,w.FromUtc);
        Assert.Equal(a.Observations[4].PeriodEndUtc,w.ThroughUtc);
        Assert.Equal(3,w.FirstTailCount);
        Assert.Equal(3,w.SecondTailCount);
        Assert.Equal(2,w.JointTailCount);
        Assert.Equal(2m/3,w.SecondTailGivenFirst);
    }

    [Fact]
    public void Constant_variance_and_no_tail_are_not_fake_zero_correlations()
    {
        var a=Series("asset-a",[.01m,.01m,.01m,.01m,.01m]);
        var b=Series("asset-b",[.01m,.02m,.03m,.04m,.05m]);
        var window=Assert.Single(Analyze(a,b).Windows);
        Assert.Null(window.Pearson);
        Assert.Equal("INSUFFICIENT_VARIATION",window.Status);
        Assert.Null(window.SecondTailGivenFirst);
        Assert.Equal(0,window.JointTailCount);
    }

    [Fact]
    public void Gap_duplicate_and_unaligned_periods_are_not_silently_imputed()
    {
        var a=Series("asset-a",[-.04m,-.02m,0,.02m,.04m,.05m]);
        var b=Series("asset-b",[-.04m,-.02m,0,.02m,.04m,.05m]);
        Assert.Throws<ArgumentException>(()=>Analyze(a,b with{Observations=b.Observations.Where((_,i)=>i!=2).ToArray()}));
        var rows=b.Observations.ToArray();rows[2]=rows[1];
        Assert.Throws<ArgumentException>(()=>Analyze(a,b with{Observations=rows}));
        rows=b.Observations.Select(x=>x with{PeriodEndUtc=x.PeriodEndUtc.AddHours(-1)}).ToArray();
        Assert.Throws<ArgumentException>(()=>Analyze(a,b with{Observations=rows}));
    }

    [Fact]
    public void Mixed_currency_or_return_basis_are_not_comparable()
    {
        decimal[] data=[-.04m,-.02m,0,.02m,.04m];
        var a=Series("asset-a",data);
        Assert.Throws<ArgumentException>(()=>Analyze(a,Series("asset-b",data,"USD")));
        Assert.Throws<ArgumentException>(()=>Analyze(a,Series("asset-b",data,basis:"daily-simple-gross")));
    }

    [Fact]
    public void Future_late_or_stale_data_cannot_be_used()
    {
        decimal[] data=[-.04m,-.02m,0,.02m,.04m];
        var a=Series("asset-a",data);var b=Series("asset-b",data);
        var rows=b.Observations.ToArray();rows[^1]=rows[^1] with{PublishedUtc=Now.AddMinutes(1)};
        Assert.Throws<ArgumentException>(()=>Analyze(a,b with{Observations=rows}));
        rows=b.Observations.ToArray();rows[0]=rows[0] with{PublishedUtc=rows[0].PeriodEndUtc.AddMinutes(-1)};
        Assert.Throws<ArgumentException>(()=>Analyze(a,b with{Observations=rows}));
        Assert.Throws<ArgumentException>(()=>RacCorrelationIntelligence.Analyze(a,b,Day,5,-.02m,Now.AddDays(4),Day));
    }

    [Fact]
    public void Canonical_hash_is_deterministic_and_binds_source_and_values()
    {
        decimal[] data=[-.04m,-.02m,0,.02m,.04m];
        var a=Series("asset-a",data);var b=Series("asset-b",data);
        var first=Analyze(a,b);
        Assert.Equal(first.EvidenceSha256,Analyze(a with{Observations=a.Observations.Reverse().ToArray()},b).EvidenceSha256);
        Assert.NotEqual(first.EvidenceSha256,Analyze(a,b with{SourceSha256=new string('C',64)}).EvidenceSha256);
        Assert.NotEqual(first.EvidenceSha256,Analyze(a,Series("asset-b",[-.04m,-.02m,.01m,.02m,.04m])).EvidenceSha256);
    }

    [Fact]
    public void Minimum_sample_and_dimensions_are_enforced()
    {
        var a=Series("asset-a",[-.04m,-.02m,0,.02m]);
        var b=Series("asset-b",[-.04m,-.02m,0,.02m]);
        Assert.Throws<ArgumentException>(()=>Analyze(a,b,4));
        Assert.Throws<ArgumentException>(()=>Analyze(a,b,5));
        Assert.Throws<ArgumentException>(()=>Analyze(a,a,5));
    }
}
