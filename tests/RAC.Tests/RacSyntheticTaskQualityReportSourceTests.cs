using RAC.Application;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;
using Source=RAC.Application.RacSyntheticTaskQualityReportSource;

namespace RAC.Tests;

public sealed class RacSyntheticTaskQualityReportSourceTests
{
    private static readonly Window Jan=new(new(2028,1,1),new(2028,2,1));
    private static readonly Source.TaskRecord A=new("demo-task-a",new(2028,1,1),true,new(0,false));
    private static readonly Source.TaskRecord B=new("demo-task-b",new(2028,1,15),false,new(100,true));
    private static readonly Source.TaskRecord C=new("demo-task-c",new(2028,1,31),null,null);
    private static IReadOnlyList<RacSyntheticExecutiveReportReconciliation.SourceRow> Build(params Source.TaskRecord[] records)=>
        Source.Build("PAPER_DEMO","demo-executive",Jan,records);

    [Fact]
    public void Reports_population_and_declared_coverage_without_individual_metrics()
    {
        var rows=Build(A,B,C).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(8,rows.Count);
        Assert.Equal(3m,rows["demo-task-record-count"]);
        Assert.Equal(2m,rows["demo-task-reviews-declared"]);
        Assert.Equal(1m,rows["demo-task-reviews-missing"]);
        Assert.Equal(1m,rows["demo-task-accepted-declared"]);
        Assert.Equal(50m,rows["demo-task-acceptance-percent"]);
        Assert.Equal(1m,rows["demo-task-cost-measured-records"]);
        Assert.Equal(1m,rows["demo-task-cost-estimated-records"]);
        Assert.Equal(1m,rows["demo-task-cost-missing-records"]);
        Assert.All(Build(A,B,C),r=>Assert.True(r.Metric.Unit is "COUNT" or "PERCENT"));
    }

    [Fact]
    public void No_review_is_unknown_rate_and_explicit_negative_review_is_zero_rate()
    {
        var absent=Build(C).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(0m,absent["demo-task-reviews-declared"]);
        Assert.Equal(1m,absent["demo-task-reviews-missing"]);
        Assert.Null(absent["demo-task-acceptance-percent"]);
        var known=Build(B with{Cost=new(0,false)}).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(0m,known["demo-task-acceptance-percent"]);
        Assert.Equal(1m,known["demo-task-cost-measured-records"]);
        Assert.Equal(0m,known["demo-task-cost-missing-records"]);
    }

    [Fact]
    public void Unknown_rate_cannot_produce_a_complete_export()
    {
        var absent=Build(C);
        var request=new RacSyntheticExecutiveReportSeries.Request("SYNTHETIC_ONLY","PAPER_DEMO","demo-executive",
            Cadence.Monthly,new(2028,2,15),1,Source.Metrics);
        var review=absent.Select(x=>x with{Value=x.Value??0m,EvidenceSha256=new string('A',64)}).ToArray();
        var report=RacSyntheticExecutiveReportReconciliation.Build(request,absent,review);
        Assert.Null(report.Package.Zip);
        Assert.Empty(report.Accepted);
        Assert.Contains(report.Findings,x=>x.StartsWith("UNKNOWN_VALUE:demo-task-acceptance-percent",StringComparison.Ordinal));
    }

    [Fact]
    public void Canonical_evidence_binds_record_identity_date_and_declaration()
    {
        Assert.Equal(Build(A,B,C),Build(C,B,A));
        Assert.NotEqual(Build(A)[0].EvidenceSha256,Build(A with{TaskId="demo-task-d"})[0].EvidenceSha256);
        Assert.NotEqual(Build(A)[0].EvidenceSha256,Build(A with{RecordedOn=new(2028,1,2)})[0].EvidenceSha256);
        Assert.NotEqual(Build(A)[0].EvidenceSha256,Build(A with{Cost=new(1,false)})[0].EvidenceSha256);
        Assert.All(Build(A),r=>Assert.Equal(64,r.EvidenceSha256.Length));
    }

    [Fact]
    public void Nonfictional_scope_duplicate_and_outside_window_records_are_rejected()
    {
        Assert.Throws<ArgumentException>(()=>Build());
        Assert.Throws<ArgumentException>(()=>Build(A,A));
        Assert.Throws<ArgumentException>(()=>Build(A with{TaskId="real-task"}));
        Assert.Throws<ArgumentException>(()=>Build(A with{RecordedOn=Jan.StartInclusive.AddDays(-1)}));
        Assert.Throws<ArgumentException>(()=>Build(A with{RecordedOn=Jan.EndExclusive}));
        Assert.Throws<ArgumentException>(()=>Build(A with{Cost=new(-1,false)}));
        Assert.Throws<ArgumentException>(()=>Source.Build("LIVE","demo-executive",Jan,[A]));
    }

    [Fact]
    public void Existing_operations_preview_reports_coverage_in_two_closed_months()
    {
        var result=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,2,[Category.Operations]));
        Assert.NotNull(result.Package.Zip);
        Assert.Equal(58,result.Metrics.Count);
        Assert.Contains(result.Metrics,m=>m.Period==Jan&&m.Name=="demo-task-reviews-missing"&&m.Value=="1");
        Assert.Contains(result.Metrics,m=>m.Period==Jan&&m.Name=="demo-task-acceptance-percent"&&m.Value=="50");
        Assert.Contains(result.Metrics,m=>m.Period==Jan&&m.Name=="demo-task-cost-missing-records"&&m.Value=="1");
        Assert.Contains(result.Metrics,m=>m.Period.StartInclusive==new DateOnly(2028,2,1)&&m.Name=="demo-task-acceptance-percent"&&m.Value=="0");
        Assert.Contains(result.Metrics,m=>m.Period.StartInclusive==new DateOnly(2028,2,1)&&m.Name=="demo-task-cost-missing-records"&&m.Value=="0");
        Assert.False(result.Package.RealDataVerified);
        Assert.False(result.Package.TradingAuthorized);
        Assert.False(result.ReportDelivered);
    }
}