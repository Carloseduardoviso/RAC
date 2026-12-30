using Audit=RAC.Application.RacSyntheticDeliveryReceiptAudit;
namespace RAC.Tests;
public sealed class RacSyntheticDeliveryReceiptAuditTests
{
    private static readonly DateTimeOffset At=new(2026,12,20,12,0,0,TimeSpan.Zero);
    private static readonly Audit.Expected A=new("demo-report-a","demo-channel-a",At.AddMinutes(-20),new string('A',64));
    private static readonly Audit.Expected B=new("demo-report-b","demo-channel-b",At.AddMinutes(-20),new string('B',64));
    private static Audit.Receipt Row(Audit.Expected x,string status="RECORDED_DECLARATION")=>
        new(x.ReportId,x.ChannelId,status,At.AddMinutes(-10),x.Digest);
    private static Audit.Report Inspect(params Audit.Receipt[] rows)=>Audit.Inspect("SYNTHETIC_ONLY",At,[A,B],rows);

    [Fact]
    public void Counts_declared_receipts_and_preserves_missing_denominator()
    {
        var r=Inspect(Row(A));
        Assert.Equal(2,r.ExpectedCount);
        Assert.Equal(1,r.MatchingDeclarations);
        Assert.Equal(1,r.MissingCount);
        Assert.False(r.DeliveryVerified);
        Assert.False(r.MessageSent);
        Assert.False(r.RetryScheduled);
    }

    [Fact]
    public void Failed_or_inconsistent_receipts_do_not_count_as_matching()
    {
        var r=Inspect(Row(A,"FAILURE_DECLARATION"),Row(B) with{Digest=new string('C',64)});
        Assert.Equal(0,r.MatchingDeclarations);
        Assert.Equal(1,r.FailureCount);
        Assert.Contains("DIGEST_MISMATCH:demo-report-b",r.Findings);
    }

    [Fact]
    public void Receipt_for_future_or_wrong_channel_is_not_counted()
    {
        var r=Inspect(Row(A) with{ObservedUtc=At.AddSeconds(1)},Row(B) with{ChannelId=A.ChannelId});
        Assert.Equal(0,r.MatchingDeclarations);
        Assert.Contains("OBSERVATION_TIME_INVALID:demo-report-a",r.Findings);
        Assert.Contains("CHANNEL_MISMATCH:demo-report-b",r.Findings);
    }

    [Fact]
    public void Rejects_duplicates_unknown_reports_and_live_mode()
    {
        Assert.Throws<ArgumentException>(()=>Inspect(Row(A),Row(A)));
        Assert.Throws<ArgumentException>(()=>Inspect(Row(A) with{ReportId="demo-unknown"}));
        Assert.Throws<ArgumentException>(()=>Audit.Inspect("LIVE",At,[A,B],[Row(A)]));
    }

    [Fact]
    public void Digest_binds_exact_declared_receipts_and_is_order_independent()
    {
        var a=Inspect(Row(A),Row(B));var b=Inspect(Row(B),Row(A));
        Assert.Equal(2,a.MatchingDeclarations);
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,Inspect(Row(A)).EvidenceSha256);
    }
}
