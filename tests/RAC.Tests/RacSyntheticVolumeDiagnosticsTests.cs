using RAC.Application;
using static RAC.Application.RacSyntheticVolumeDiagnostics;
namespace RAC.Tests;

public sealed class RacSyntheticVolumeDiagnosticsTests
{
    private static readonly DateTimeOffset Start=new(2027,1,1,0,0,0,TimeSpan.Zero);
    private static readonly TimeSpan Width=TimeSpan.FromHours(1);
    private static readonly DateTimeOffset AsOf=Start.AddHours(5);
    private static Bucket Row(int i,long? buy,long? sell,char hash)=>new(
        Start.AddHours(i),Start.AddHours(i+1),Start.AddHours(i+1).AddMinutes(10),
        buy,sell,new string(hash,64));
    private static Bucket[] Rows()=>[Row(0,60,40,'A'),Row(1,10,30,'B'),Row(2,0,0,'C')];
    private static Report Run(Bucket[] rows)=>Build("SYNTHETIC_ONLY","demo-volume",Start,Width,3,
        AsOf,TimeSpan.FromMinutes(30),rows);

    [Fact]
    public void Equal_aggregate_buy_and_sell_can_have_unequal_average_bucket_imbalance()
    {
        var r=Run(Rows());
        Assert.Equal("DECLARED_DESCRIPTIVE_ONLY",r.Status);
        Assert.Equal(70L,r.Metrics!.BuyerVolume);
        Assert.Equal(70L,r.Metrics.SellerVolume);
        Assert.Equal(0m,r.Metrics.VolumeWeightedImbalance);
        Assert.Equal(-.15m,r.Metrics.MeanDefinedBucketImbalance);
        Assert.Equal(2,r.Metrics.DefinedBuckets);Assert.Equal(3,r.Metrics.TotalBuckets);
        Assert.False(r.TradingAuthorized);Assert.False(r.PredictionProvided);
        Assert.False(r.IndependentDataVerified);
    }

    [Fact]
    public void Complete_zero_volume_is_not_evidence_absence_and_has_no_ratio()
    {
        var r=Run([Row(0,0,0,'A'),Row(1,0,0,'B'),Row(2,0,0,'C')]);
        Assert.Equal("DECLARED_DESCRIPTIVE_ONLY",r.Status);
        Assert.Equal(0L,r.Metrics!.BuyerVolume);
        Assert.Null(r.Metrics.VolumeWeightedImbalance);
        Assert.Null(r.Metrics.MeanDefinedBucketImbalance);
        Assert.Equal(0,r.Metrics.DefinedBuckets);
    }

    [Fact]
    public void Missing_unclassified_and_late_buckets_are_not_imputed()
    {
        var rows=Rows();
        var missing=Run(rows[..^1]);Assert.Null(missing.Metrics);
        Assert.Contains(missing.Findings,x=>x.Contains("MISSING_BUCKET"));
        var unknown=Run([rows[0] with{BuyerVolume=null},rows[1],rows[2]]);
        Assert.Null(unknown.Metrics);Assert.Contains(unknown.Findings,x=>x.Contains("UNKNOWN_CLASSIFICATION"));
        var late=Run([rows[0] with{AvailableUtc=Start.AddHours(2)},rows[1],rows[2]]);
        Assert.Null(late.Metrics);Assert.Contains(late.Findings,x=>x.Contains("LATE_BUCKET"));
    }

    [Fact]
    public void Conflicting_known_buckets_are_not_resolved_by_higher_volume()
    {
        var rows=Rows();var r=Run([..rows,rows[0] with{BuyerVolume=9999}]);
        Assert.Null(r.Metrics);Assert.Contains(r.Findings,x=>x.Contains("CONFLICTING_BUCKET"));
    }

    [Fact]
    public void Canonical_replay_ignores_future_and_exact_duplicates()
    {
        var rows=Rows();var r=Run(rows);
        Assert.Equal(r.EvidenceSha256,Run(rows.Reverse().ToArray()).EvidenceSha256);
        Assert.Equal(r.EvidenceSha256,Run([..rows,rows[0]]).EvidenceSha256);
        Assert.Equal(r.EvidenceSha256,Run([..rows,rows[0] with{AvailableUtc=AsOf.AddHours(1),BuyerVolume=9999}]).EvidenceSha256);
        Assert.NotEqual(r.EvidenceSha256,Run([rows[0] with{BuyerVolume=61},rows[1],rows[2]]).EvidenceSha256);
    }

    [Fact]
    public void Rejects_bad_scope_negative_volume_and_unaligned_timestamps()
    {
        var rows=Rows();
        Assert.Throws<ArgumentException>(()=>Build("LIVE","demo-volume",Start,Width,3,AsOf,TimeSpan.FromMinutes(30),rows));
        Assert.Throws<ArgumentException>(()=>Build("SYNTHETIC_ONLY","actual",Start,Width,3,AsOf,TimeSpan.FromMinutes(30),rows));
        Assert.Throws<ArgumentException>(()=>Run([rows[0] with{BuyerVolume=-1},rows[1],rows[2]]));
        Assert.Throws<ArgumentException>(()=>Run([rows[0] with{StartUtc=Start.AddMinutes(1)},rows[1],rows[2]]));
        Assert.Throws<ArgumentException>(()=>Run([rows[0] with{AvailableUtc=Start},rows[1],rows[2]]));
    }
}
