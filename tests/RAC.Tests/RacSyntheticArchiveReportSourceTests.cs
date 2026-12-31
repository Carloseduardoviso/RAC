using RAC.Application;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;
using Entry=RAC.Application.RacSyntheticArchiveLifecycle.Entry;
using Retention=RAC.Application.RacSyntheticRetentionCalendar.Category;
using Source=RAC.Application.RacSyntheticArchiveReportSource;

namespace RAC.Tests;

public sealed class RacSyntheticArchiveReportSourceTests
{
    private static readonly Window Jan=new(new(2028,1,1),new(2028,2,1));
    private static readonly Entry A=new("DEMO-A","HISTORICAL",100,Retention.General,new(2028,1,1),30,false);
    private static readonly Entry B=new("DEMO-B","HISTORICAL",200,Retention.Audit,new(2028,1,1),30,false);
    private static readonly Entry C=new("DEMO-C","QUARANTINE",50,Retention.General,new(2028,1,2),null,false);
    private static readonly Entry D=new("DEMO-D","SCIENTIFIC",80,Retention.General,new(2028,1,1),60,false);
    private static IReadOnlyList<RacSyntheticExecutiveReportReconciliation.SourceRow> Build(params Entry[] entries)=>
        Source.Build("PAPER_DEMO","demo-executive",Jan,entries);

    [Fact]
    public void Closed_period_snapshot_preserves_protected_unknown_due_and_not_due()
    {
        var rows=Build(A,B,C,D).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(5,rows.Count);
        Assert.Equal(4m,rows["demo-archive-documents"]);
        Assert.Equal(1m,rows["demo-archive-review-due"]);
        Assert.Equal(1m,rows["demo-archive-review-not-due"]);
        Assert.Equal(1m,rows["demo-archive-protected"]);
        Assert.Equal(1m,rows["demo-archive-review-unknown"]);
    }

    [Fact]
    public void Last_inclusive_day_is_used_and_future_declaration_rejected()
    {
        var later=A with { CreatedOn=new(2028,1,31),ReviewAfterDays=0 };
        Assert.Equal(1m,Build(later).Single(x=>x.Metric.Name=="demo-archive-review-due").Value);
        Assert.Throws<ArgumentException>(()=>Build(later with { CreatedOn=Jan.EndExclusive }));
        Assert.Equal(1m,Build(A with { CreatedOn=new(2027,12,1) }).Single(x=>x.Metric.Name=="demo-archive-review-due").Value);
    }

    [Fact]
    public void Evidence_is_stable_for_input_order_and_binds_inventory_content()
    {
        Assert.Equal(Build(A,B,C,D),Build(D,C,B,A));
        Assert.NotEqual(Build(A)[0].EvidenceSha256,Build(A with { DeclaredBytes=101 })[0].EvidenceSha256);
        Assert.All(Build(A),row=>Assert.Equal(64,row.EvidenceSha256.Length));
    }

    [Fact]
    public void Rejects_nonfictional_scope_duplicate_or_missing_population()
    {
        Assert.Throws<ArgumentException>(()=>Build());
        Assert.Throws<ArgumentException>(()=>Build(A,A));
        Assert.Throws<ArgumentException>(()=>Build(A with { Id="EXTERNAL-A" }));
        Assert.Throws<ArgumentException>(()=>Source.Build("LIVE","demo-executive",Jan,[A]));
        Assert.Throws<ArgumentException>(()=>Source.Build("PAPER_DEMO","external",Jan,[A]));
        Assert.Throws<ArgumentException>(()=>Source.Build("PAPER_DEMO","demo-executive",new Window(Jan.EndExclusive,Jan.EndExclusive),[A]));
    }

    [Fact]
    public void Portal_preview_reconciles_closed_archive_snapshots_without_deletion_authority()
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,2,[Category.Operations]));
        Assert.NotNull(preview.Package.Zip);
        Assert.Equal(58,preview.Metrics.Count);
        Assert.Contains(preview.Metrics,m=>m.Period==Jan&&m.Name=="demo-archive-documents"&&m.Value=="4");
        Assert.Contains(preview.Metrics,m=>m.Period==Jan&&m.Name=="demo-archive-protected"&&m.Value=="1");
        Assert.Contains(preview.Metrics,m=>m.Period.StartInclusive==new DateOnly(2028,2,1)&&m.Name=="demo-archive-documents"&&m.Value=="5");
        Assert.Contains(preview.Metrics,m=>m.Period.StartInclusive==new DateOnly(2028,2,1)&&m.Name=="demo-archive-review-due"&&m.Value=="2");
        Assert.False(preview.Package.RealDataVerified);
        Assert.False(preview.Package.TradingAuthorized);
        Assert.False(preview.ReportDelivered);
    }
}