using RAC.Application;
using static RAC.Application.RacBlockResampling;

namespace RAC.Tests;

public sealed class RacBlockResamplingTests
{
    private static readonly DateTimeOffset Frozen=DateTimeOffset.Parse("2026-12-22T10:00:00Z");
    private static ResamplingPlan Plan()=>new("synthetic-study","generic-metric",3,1000,1729,
        Frozen,Frozen.AddHours(1),Enumerable.Range(1,10).Select(i=>$"block-{i:D2}").ToArray());
    private static Block[] Blocks(ResamplingPlan p,bool constant=false)=>p.BlockIds.Select((id,i)=>
        new Block(id,CreatePlanHash(p),i.ToString("X64"),Frozen.AddMinutes(5+i),
            Enumerable.Repeat(constant?4m:i<5?0m:10m,p.ObservationsPerBlock).ToArray())).ToArray();
    private static Assessment Run(ResamplingPlan plan,IReadOnlyList<Block> blocks)=>
        Analyze(plan,blocks,Frozen.AddHours(2));

    [Fact]
    public void Constant_metric_produces_degenerate_empirical_distribution()
    {
        var p=Plan();var result=Run(p,Blocks(p,true));
        Assert.Equal(4m,result.ObservedMean);
        Assert.Equal(4m,result.EmpiricalP05);
        Assert.Equal(4m,result.EmpiricalP95);
        Assert.Equal(30,result.ObservationCount);
        Assert.Equal(1000,result.Replicates);
    }

    [Fact]
    public void Block_resampling_has_reproducible_nontrivial_descriptive_quantiles()
    {
        var p=Plan();var b=Blocks(p);
        var a=Run(p,b);
        Assert.Equal(5m,a.ObservedMean);
        Assert.InRange(a.EmpiricalP05,0m,4m);
        Assert.InRange(a.EmpiricalP95,6m,10m);
        Assert.Equal(decimal.Truncate(a.EmpiricalP05),a.EmpiricalP05);
        Assert.Equal(decimal.Truncate(a.EmpiricalP95),a.EmpiricalP95);
        Assert.Equal(a,Run(p,b.Reverse().ToArray()));
        Assert.Equal(a,Run(p with{BlockIds=p.BlockIds.Reverse().ToArray()},b));
        Assert.False(a.CausalEffectEstablished);
        Assert.False(a.ConfidenceCoverageVerified);
        Assert.False(a.IndependenceVerified);
        Assert.False(a.ScientificValidationEstablished);
        Assert.False(a.TradingAuthorized);
    }

    [Fact]
    public void Plan_commitment_binds_seed_dimensions_block_ids_and_time()
    {
        var p=Plan();var hash=CreatePlanHash(p);
        Assert.NotEqual(hash,CreatePlanHash(p with{Seed=1730}));
        Assert.NotEqual(hash,CreatePlanHash(p with{Replicates=1001}));
        Assert.NotEqual(hash,CreatePlanHash(p with{ObservationsPerBlock=4}));
        Assert.NotEqual(hash,CreatePlanHash(p with{WindowEndUtc=Frozen.AddHours(2)}));
        Assert.NotEqual(hash,CreatePlanHash(p with{BlockIds=[..p.BlockIds.Take(9),"block-11"]}));
        Assert.Throws<ArgumentException>(()=>Run(p with{Seed=1730},Blocks(p)));
    }

    [Fact]
    public void Missing_duplicate_unknown_and_reused_evidence_blocks_are_rejected()
    {
        var p=Plan();var b=Blocks(p);
        Assert.Throws<ArgumentException>(()=>Run(p,b.Skip(1).ToArray()));
        Assert.Throws<ArgumentException>(()=>Run(p,[b[1],..b.Skip(1)]));
        Assert.Throws<ArgumentException>(()=>Run(p,[b[0] with{BlockId="unknown"},..b.Skip(1)]));
        Assert.Throws<ArgumentException>(()=>Run(p,[b[0] with{EvidenceSha256=b[1].EvidenceSha256},..b.Skip(1)]));
    }

    [Fact]
    public void Window_must_be_closed_and_observation_cannot_precede_freeze_or_follow_window()
    {
        var p=Plan();var b=Blocks(p);
        Assert.Throws<ArgumentException>(()=>Analyze(p,b,Frozen.AddMinutes(59)));
        Assert.Throws<ArgumentException>(()=>Run(p,[b[0] with{ObservedUtc=Frozen},..b.Skip(1)]));
        Assert.Throws<ArgumentException>(()=>Run(p,[b[0] with{ObservedUtc=p.WindowEndUtc.AddSeconds(1)},..b.Skip(1)]));
    }

    [Fact]
    public void Evidence_hash_binds_metric_values_and_source_digest()
    {
        var p=Plan();var b=Blocks(p);
        var a=Run(p,b);
        Assert.NotEqual(a.EvidenceSha256,Run(p,[b[0] with{EvidenceSha256=new string('A',64)},..b.Skip(1)]).EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,Run(p,[b[0] with{Values=[1m,0m,0m]},..b.Skip(1)]).EvidenceSha256);
        Assert.NotEqual(a.ResamplingSha256,Run(p,[b[0] with{Values=[1m,0m,0m]},..b.Skip(1)]).ResamplingSha256);
    }

    [Fact]
    public void Invalid_dimensions_and_values_are_not_silently_truncated()
    {
        var p=Plan();var b=Blocks(p);
        Assert.Throws<ArgumentException>(()=>CreatePlanHash(p with{Seed=0}));
        Assert.Throws<ArgumentException>(()=>CreatePlanHash(p with{Replicates=99}));
        Assert.Throws<ArgumentException>(()=>CreatePlanHash(p with{Replicates=5001}));
        Assert.Throws<ArgumentException>(()=>CreatePlanHash(p with{ObservationsPerBlock=2}));
        Assert.Throws<ArgumentException>(()=>CreatePlanHash(p with{BlockIds=p.BlockIds.Skip(1).ToArray()}));
        Assert.Throws<ArgumentException>(()=>Run(p,[b[0] with{Values=[1m,2m]},..b.Skip(1)]));
        Assert.Throws<ArgumentException>(()=>Run(p,[b[0] with{Values=[decimal.MaxValue,0m,0m]},..b.Skip(1)]));
    }

    [Fact]
    public void Different_prespecified_seed_changes_resampled_distribution_digest()
    {
        var p=Plan();var other=p with{Seed=1730};
        var a=Run(p,Blocks(p));var b=Run(other,Blocks(other));
        Assert.Equal(a.ObservedMean,b.ObservedMean);
        Assert.NotEqual(a.PlanSha256,b.PlanSha256);
        Assert.NotEqual(a.ResamplingSha256,b.ResamplingSha256);
    }
}