using RAC.Application;
using static RAC.Application.RacSyntheticCapitalFlowReport;
namespace RAC.Tests;

public sealed class RacSyntheticCapitalFlowReportTests
{
    private static readonly DateTimeOffset Start=new(2027,1,1,0,0,0,TimeSpan.Zero), End=Start.AddDays(7);
    private static readonly DateTimeOffset AsOf=End.AddDays(4);
    private static readonly Scope A=new("demo-north","BRL","demo-source-a"),B=new("demo-south","USD","demo-source-b");
    private static Observation Row(Scope scope,long incoming,long outgoing,char digest)=>new(scope,Start,End,
        End.AddDays(1),End.AddDays(2),incoming,outgoing,"DECLARED_COMPLETE",new string(digest,64));
    private static Observation[] Rows()=>[Row(A,12000,5000,'A'),Row(B,1000,2500,'B')];
    private static Report Run(Observation[] rows)=>Build("SYNTHETIC_ONLY",Start,End,AsOf,TimeSpan.FromDays(3),[A,B],rows);

    [Fact]
    public void Complete_scope_preserves_currency_and_net_flow_with_explicit_lags()
    {
        var r=Run(Rows());
        Assert.Equal("DECLARED_FLOW_COMPARISON_ONLY",r.Status);
        var a=Assert.Single(r.Rows,x=>x.Scope==A);var b=Assert.Single(r.Rows,x=>x.Scope==B);
        Assert.Equal(12000L,a.InflowMinorUnits);
        Assert.Equal(5000L,a.OutflowMinorUnits);
        Assert.Equal(7000L,a.NetMinorUnits);
        Assert.Equal(-1500L,b.NetMinorUnits);
        Assert.Equal(TimeSpan.FromDays(1),a.PublicationLag);
        Assert.Equal(TimeSpan.FromDays(2),a.AvailabilityLag);
        Assert.False(r.SourceVerified);Assert.False(r.TradingAuthorized);
        Assert.False(r.RecommendationProvided);
    }

    [Fact]
    public void Missing_delayed_or_low_quality_data_withhold_amounts_not_zero()
    {
        var rows=Rows();
        var missing=Run(rows[..1]);
        Assert.Equal("EVIDENCE_INCOMPLETE",missing.Status);
        Assert.Null(Assert.Single(missing.Rows,x=>x.Scope==B).NetMinorUnits);
        var late=Run([rows[0],rows[1] with{AvailableUtc=End.AddDays(4)}]);
        var b=Assert.Single(late.Rows,x=>x.Scope==B);
        Assert.Equal("LATE_DECLARATION",b.Status);Assert.Null(b.InflowMinorUnits);
        Assert.Equal(TimeSpan.FromDays(4),b.AvailabilityLag);
        var low=Run([rows[0],rows[1] with{Quality="UNKNOWN"}]);
        Assert.Equal("QUALITY_UNCONFIRMED",Assert.Single(low.Rows,x=>x.Scope==B).Status);
        Assert.Null(Assert.Single(low.Rows,x=>x.Scope==B).NetMinorUnits);
    }

    [Fact]
    public void Conflicting_known_observations_do_not_choose_a_winner()
    {
        var rows=Rows();var r=Run([..rows,rows[0] with{InflowMinorUnits=99999}]);
        var a=Assert.Single(r.Rows,x=>x.Scope==A);
        Assert.Equal("CONFLICTING_DECLARATIONS",a.Status);Assert.Null(a.NetMinorUnits);
        Assert.Equal("EVIDENCE_INCOMPLETE",r.Status);
    }

    [Fact]
    public void Digests_are_order_independent_and_future_declarations_do_not_change_history()
    {
        var rows=Rows();var r=Run(rows);
        Assert.Equal(r.EvidenceSha256,Run(rows.Reverse().ToArray()).EvidenceSha256);
        Assert.Equal(r.EvidenceSha256,Run([..rows,rows[0]]).EvidenceSha256);
        Assert.Equal(r.EvidenceSha256,Run([..rows,rows[0] with{AvailableUtc=AsOf.AddDays(1),InflowMinorUnits=99999}]).EvidenceSha256);
        Assert.NotEqual(r.EvidenceSha256,Run([rows[0] with{InflowMinorUnits=12001},rows[1]]).EvidenceSha256);
    }

    [Fact]
    public void Rejects_mixed_scope_invalid_time_negative_amounts_and_nonfictional_mode()
    {
        var rows=Rows();
        Assert.Throws<ArgumentException>(()=>Run([rows[0],rows[1] with{OutflowMinorUnits=-1}]));
        Assert.Throws<ArgumentException>(()=>Run([rows[0],rows[1] with{PublishedUtc=End.AddDays(-1)}]));
        Assert.Throws<ArgumentException>(()=>Run([rows[0],rows[1] with{Scope=B with{SourceId="demo-other"}}]));
        Assert.Throws<ArgumentException>(()=>Build("LIVE",Start,End,AsOf,TimeSpan.FromDays(3),[A,B],rows));
        Assert.Throws<ArgumentException>(()=>Build("SYNTHETIC_ONLY",Start,End,AsOf,TimeSpan.FromDays(3),[A,A],rows));
    }
}
