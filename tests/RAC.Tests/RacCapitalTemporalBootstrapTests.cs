using RAC.Application;

namespace RAC.Tests;

public sealed class RacCapitalTemporalBootstrapTests
{
    private static readonly DateTimeOffset Cutoff = new(2026,12,1,0,0,0,TimeSpan.Zero);

    private static RacCapitalTemporalBootstrap.Observation[] Series(params decimal[] returns) =>
        returns.Select((value,index) =>
        {
            var month = new DateOnly(2025,12,1).AddMonths(index);
            var available = new DateTimeOffset(month.AddMonths(1).ToDateTime(TimeOnly.MinValue),TimeSpan.Zero);
            return new RacCapitalTemporalBootstrap.Observation(month,available,value);
        }).ToArray();

    private static RacCapitalTemporalBootstrap.Settings Settings(int block=3,int horizon=12,
        int paths=128,uint seed=27,decimal baseCost=0m,decimal stressedCost=.02m,
        decimal adverseReturnHaircut=.05m,decimal floor=60m) =>
        new(block,horizon,paths,seed,baseCost,stressedCost,adverseReturnHaircut,floor);

    [Fact]
    public void Full_block_preserves_loss_recovery_order_and_crossing_is_not_ending_loss()
    {
        var series=Series([-.5m,1m,..Enumerable.Repeat(0m,10)]);
        var report=RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,series,
            Settings(block:12,baseCost:0,stressedCost:0,adverseReturnHaircut:0));
        Assert.Equal("SYNTHETIC_MOVING_BLOCK_BOOTSTRAP_ONLY",report.Status);
        Assert.Equal(128,report.PathCount);
        Assert.Equal(100m,report.Base.EndingP05);
        Assert.Equal(100m,report.Base.EndingP50);
        Assert.Equal(100m,report.Base.EndingP95);
        Assert.Equal(128,report.Base.FloorCrossingPaths);
        Assert.Equal(.5m,report.Base.WorstDrawdown);
        Assert.Equal(report.Base,report.Stress);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.TransferAuthorized);
        Assert.False(report.RiskIncreaseAuthorized);
        Assert.False(report.ReturnGuaranteed);
        Assert.False(report.ProspectiveProbabilityVerified);
        Assert.False(report.SourceAuthenticated);
    }

    [Fact]
    public void Stress_cost_and_return_haircut_are_paired_and_bounded_at_zero()
    {
        var series=Series(Enumerable.Repeat(0m,12).ToArray());
        var report=RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,series,
            Settings(horizon:3,baseCost:0,stressedCost:.1m,adverseReturnHaircut:.1m,floor:60m));
        Assert.Equal(100m,report.Base.EndingP50);
        Assert.Equal(53.1441m,report.Stress.EndingP50); // 100 * (0.9 * 0.9)^3
        Assert.Equal(0,report.Base.FloorCrossingPaths);
        Assert.Equal(128,report.Stress.FloorCrossingPaths);
        Assert.Equal(128,report.StressWorseEndingPaths);
        Assert.Equal(0m,report.Base.WorstDrawdown);
        Assert.Equal(.468559m,report.Stress.WorstDrawdown);

        var ruin=RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,Series(Enumerable.Repeat(-1m,12).ToArray()),
            Settings(horizon:3));
        Assert.Equal(0m,ruin.Base.EndingP95);
        Assert.Equal(0m,ruin.Stress.EndingP95);
        Assert.Equal(128,ruin.Base.FloorCrossingPaths);
        Assert.Equal(1m,ruin.Base.WorstDrawdown);
    }

    [Fact]
    public void Replay_is_reproducible_and_declared_inputs_and_draws_are_bound()
    {
        var observations=Series([-.3m,-.2m,.1m,.2m,.3m,-.4m,-.1m,.02m,.03m,.08m,-.1m,.12m]);
        var settings=Settings(block:3,horizon:7);
        var first=RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,observations,settings);
        var replay=RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,observations.ToArray(),settings);
        Assert.Equal(first,replay);
        Assert.Matches("^[0-9A-F]{64}$",first.DeclarationSha256);
        Assert.Matches("^[0-9A-F]{64}$",first.DrawsSha256);
        var changedSeed=RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,observations,settings with { Seed=28 });
        Assert.NotEqual(first.DrawsSha256,changedSeed.DrawsSha256);
        Assert.NotEqual(first.DeclarationSha256,changedSeed.DeclarationSha256);
        var changedCost=RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,observations,settings with { StressCostRate=.03m });
        Assert.Equal(first.DrawsSha256,changedCost.DrawsSha256);
        Assert.NotEqual(first.DeclarationSha256,changedCost.DeclarationSha256);
        var changedBlock=RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,observations,settings with { BlockLength=4 });
        Assert.NotEqual(first.DrawsSha256,changedBlock.DrawsSha256);
        var changedSample=observations.ToArray();
        changedSample[0]=changedSample[0] with { GrossReturn=-.31m };
        var changedData=RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,changedSample,settings);
        Assert.Equal(first.DrawsSha256,changedData.DrawsSha256);
        Assert.NotEqual(first.DeclarationSha256,changedData.DeclarationSha256);
        foreach(var report in new[]{first,changedSeed,changedCost,changedBlock,changedData})
        {
            Assert.InRange(report.Base.FloorCrossingPaths,0,128);
            Assert.InRange(report.Stress.FloorCrossingPaths,report.Base.FloorCrossingPaths,128);
            Assert.InRange(report.StressWorseEndingPaths,0,128);
            Assert.True(report.Stress.EndingP05<=report.Base.EndingP05);
            Assert.True(report.Stress.EndingP50<=report.Base.EndingP50);
            Assert.True(report.Stress.EndingP95<=report.Base.EndingP95);
            Assert.InRange(report.Base.WorstDrawdown,0m,1m);
            Assert.InRange(report.Stress.WorstDrawdown,0m,1m);
        }
    }

    [Fact]
    public void Draw_fingerprint_binds_non_circular_contiguous_block_trace()
    {
        var settings=Settings(block:12,horizon:14);
        var result=RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,Series(Enumerable.Repeat(0m,12).ToArray()),settings);
        // The only valid block start is zero; each path draws 0..11 then 0..1.
        // V1 trace is row-major, each source index a four-byte little-endian integer.
        var indices=Enumerable.Range(0,12).Concat(new[]{0,1}).ToArray();
        var bytes=new byte[settings.PathCount*settings.HorizonMonths*4];
        for(var path=0;path<settings.PathCount;path++)
            for(var step=0;step<settings.HorizonMonths;step++)
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(
                    bytes.AsSpan((path*settings.HorizonMonths+step)*4,4),indices[step]);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),result.DrawsSha256);
    }

    [Fact]
    public void Rejects_invalid_temporal_sample_or_scope_instead_of_inventing_missing_data()
    {
        var series=Series(Enumerable.Repeat(.01m,12).ToArray());var settings=Settings();
        Assert.Throws<ArgumentException>(()=>RacCapitalTemporalBootstrap.Evaluate(false,Cutoff,series,settings));
        Assert.Throws<ArgumentException>(()=>RacCapitalTemporalBootstrap.Evaluate(true,Cutoff.ToOffset(TimeSpan.FromHours(1)),series,settings));
        Assert.Throws<ArgumentException>(()=>RacCapitalTemporalBootstrap.Evaluate(true,default,series,settings));
        Assert.Throws<ArgumentException>(()=>RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,series[..11],settings));
        Assert.Throws<ArgumentException>(()=>RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,series.Reverse().ToArray(),settings));
        var bad=new[]{
            series[0] with { Month=series[0].Month.AddDays(1) },
            series[0] with { AvailableUtc=Cutoff.AddTicks(1) },
            series[0] with { AvailableUtc=series[0].AvailableUtc.AddTicks(-1) },
            series[0] with { AvailableUtc=series[0].AvailableUtc.ToOffset(TimeSpan.FromHours(1)) },
            series[0] with { GrossReturn=-1.01m },
            series[0] with { GrossReturn=1.01m },
            series[1]
        };
        foreach(var row in bad)
        {
            var malformed=series.ToArray();malformed[0]=row;
            Assert.Throws<ArgumentException>(()=>RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,malformed,settings));
        }
    }

    [Fact]
    public void Rejects_unbounded_simulations_and_inverted_stress()
    {
        var series=Series(Enumerable.Repeat(0m,12).ToArray());var settings=Settings();
        var invalid=new[]{
            settings with { BlockLength=1 },settings with { BlockLength=13 },
            settings with { HorizonMonths=0 },settings with { HorizonMonths=61 },
            settings with { PathCount=127 },settings with { PathCount=2049 },
            settings with { BaseCostRate=-.01m },settings with { StressCostRate=.11m },
            settings with { BaseCostRate=.02m,StressCostRate=.01m },
            settings with { AdverseReturnHaircut=-.01m },settings with { AdverseReturnHaircut=1.01m },
            settings with { FloorIndex=0m },settings with { FloorIndex=100m }
        };
        foreach(var item in invalid)
            Assert.Throws<ArgumentException>(()=>RacCapitalTemporalBootstrap.Evaluate(true,Cutoff,series,item));
    }
}
