using RAC.Application;
using static RAC.Application.RacSyntheticEconomicSnapshotRevision;
namespace RAC.Tests;
public sealed class RacSyntheticEconomicSnapshotRevisionTests
{
    private static readonly DateOnly Start=new(2026,1,1),End=new(2026,1,31);
    private static readonly Snapshot A=new("demo-household",1,"BRL",Start,End,100000,40000,5000,3000,"demo-source-a");
    private static readonly Snapshot B=A with{Version=2,Assets=101000,Liabilities=41000,Expenses=3500,SourceId="demo-source-b"};
    private static Report Run(Snapshot next)=>Compare("SYNTHETIC_ONLY",A,next,new(2026,2,1));
    [Fact]
    public void Reports_accounting_differences_of_two_versions_of_same_period()
    {
        var r=Run(B);
        Assert.Equal(60000L,r.Previous.NetAssets);Assert.Equal(60000L,r.Revised.NetAssets);
        Assert.Equal(2000L,r.Previous.NetFlow);Assert.Equal(1500L,r.Revised.NetFlow);
        Assert.Equal(1000L,r.AssetDifference);Assert.Equal(1000L,r.LiabilityDifference);
        Assert.Equal(0L,r.NetAssetsDifference);Assert.Equal(-500L,r.NetFlowDifference);
        Assert.False(r.LiveDataVerified);Assert.False(r.PredictionProvided);
    }
    [Fact]
    public void Negative_net_assets_and_flow_are_not_clamped()
    {
        var r=Run(B with{Assets=100,Liabilities=200,Income=100,Expenses=300});
        Assert.Equal(-100L,r.Revised.NetAssets);Assert.Equal(-200L,r.Revised.NetFlow);
    }
    [Fact]
    public void Equal_values_with_new_version_preserve_provenance()
    {
        var r=Run(A with{Version=2,SourceId="demo-source-b"});
        Assert.Equal(0L,r.NetAssetsDifference);Assert.Equal(0L,r.NetFlowDifference);
        Assert.Equal("demo-source-b",r.Revised.SourceId);
        Assert.NotEqual(r.EvidenceSha256,Run(A with{Version=2,SourceId="demo-source-c"}).EvidenceSha256);
    }
    [Fact]
    public void Rejects_mixed_period_currency_identity_or_nonconsecutive_versions()
    {
        Assert.Throws<ArgumentException>(()=>Run(B with{Currency="USD"}));
        Assert.Throws<ArgumentException>(()=>Run(B with{Id="demo-other"}));
        Assert.Throws<ArgumentException>(()=>Run(B with{PeriodEnd=End.AddDays(1)}));
        Assert.Throws<ArgumentException>(()=>Run(B with{Version=3}));
    }
    [Fact]
    public void Rejects_invalid_values_future_periods_and_live_mode()
    {
        Assert.Throws<ArgumentException>(()=>Run(B with{Assets=-1}));
        Assert.Throws<ArgumentException>(()=>Run(B with{SourceId="real-source"}));
        Assert.Throws<ArgumentException>(()=>Compare("LIVE",A,B,End));
        Assert.Throws<ArgumentException>(()=>Compare("SYNTHETIC_ONLY",A,B,Start));
    }
}
