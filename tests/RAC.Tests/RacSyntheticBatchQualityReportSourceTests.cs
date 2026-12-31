using RAC.Application;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;
using Quality=RAC.Application.RacSyntheticBatchQualityReconciliation;
using Source=RAC.Application.RacSyntheticBatchQualityReportSource;

namespace RAC.Tests;

public sealed class RacSyntheticBatchQualityReportSourceTests
{
    private const string Batch="synthetic-batch-demo";
    private static readonly Window Jan=new(new(2028,1,1),new(2028,2,1));
    private static readonly string A=new('A',64),B=new('B',64),C=new('C',64);
    private static readonly Quality.SourceRow First=new(Batch,"synthetic-row-a1","synthetic-key-a",A);
    private static readonly Quality.SourceRow Duplicate=First with {RowId="synthetic-row-a2"};
    private static readonly Quality.SourceRow Conflict1=new(Batch,"synthetic-row-b1","synthetic-key-b",B);
    private static readonly Quality.SourceRow Conflict2=Conflict1 with {RowId="synthetic-row-b2",PayloadSha256=C};
    private static readonly Quality.SourceRow[] Input=[First,Duplicate,Conflict1,Conflict2];
    private static readonly Quality.Request Request=new(Batch,Input.Select(x=>x.RowId).ToArray(),true);
    private static readonly Quality.AcceptedRow[] Accepted=[new(Batch,First.LogicalKey,A,[First.RowId,Duplicate.RowId])];
    private static readonly Quality.QuarantineReceipt[] Quarantine=[new(Batch,Conflict1.RowId,Conflict1.LogicalKey,B),
        new(Batch,Conflict2.RowId,Conflict2.LogicalKey,C)];

    private static IReadOnlyList<RacSyntheticExecutiveReportReconciliation.SourceRow> Build(
        Quality.Request request,IReadOnlyList<Quality.SourceRow> input,
        IReadOnlyList<Quality.AcceptedRow> accepted,IReadOnlyList<Quality.QuarantineReceipt> quarantine)=>
        Source.Build("PAPER_DEMO","demo-executive",Jan,request,input,accepted,quarantine);

    [Fact]
    public void Complete_batch_reports_conserved_declared_counts()
    {
        var rows=Build(Request,Input,Accepted,Quarantine).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(5,rows.Count);
        Assert.Equal(4m,rows["demo-batch-expected-rows"]);
        Assert.Equal(4m,rows["demo-batch-input-rows"]);
        Assert.Equal(1m,rows["demo-batch-retained-rows"]);
        Assert.Equal(1m,rows["demo-batch-duplicate-rows"]);
        Assert.Equal(2m,rows["demo-batch-quarantine-receipts"]);
    }

    [Fact]
    public void Complete_conflicting_batch_reports_explicit_zero_retained_not_missing()
    {
        var result=Build(Request with{ExpectedSourceRowIds=[Conflict1.RowId,Conflict2.RowId]},
            [Conflict1,Conflict2],[],Quarantine).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(2m,result["demo-batch-input-rows"]);
        Assert.Equal(0m,result["demo-batch-retained-rows"]);
        Assert.Equal(0m,result["demo-batch-duplicate-rows"]);
        Assert.Equal(2m,result["demo-batch-quarantine-receipts"]);
    }

    [Fact]
    public void Incomplete_population_keeps_expected_known_and_observations_unknown()
    {
        var rows=Build(Request,[],[],[]);
        Assert.Equal(4m,rows.Single(x=>x.Metric.Name=="demo-batch-expected-rows").Value);
        Assert.All(rows.Where(x=>x.Metric.Name!="demo-batch-expected-rows"),x=>Assert.Null(x.Value));
        var incomplete=Build(Request,Input,Accepted,[Quarantine[0]]);
        Assert.All(incomplete.Where(x=>x.Metric.Name!="demo-batch-expected-rows"),x=>Assert.Null(x.Value));
        var series=new RacSyntheticExecutiveReportSeries.Request("SYNTHETIC_ONLY","PAPER_DEMO","demo-executive",
            Cadence.Monthly,new(2028,2,15),1,Source.Metrics);
        var review=incomplete.Select(x=>x with{Value=x.Value??0m,EvidenceSha256=new string('D',64)}).ToArray();
        var report=RacSyntheticExecutiveReportReconciliation.Build(series,incomplete,review);
        Assert.Null(report.Package.Zip);
        Assert.Empty(report.Accepted);
        Assert.Contains(report.Findings,x=>x.StartsWith("UNKNOWN_VALUE:",StringComparison.Ordinal));
    }

    [Fact]
    public void Evidence_is_order_invariant_but_binds_dispositions()
    {
        var complete=Build(Request,Input,Accepted,Quarantine);
        var reordered=Build(Request with{ExpectedSourceRowIds=Request.ExpectedSourceRowIds.Reverse().ToArray()},
            Input.Reverse().ToArray(),[Accepted[0] with{SourceRowIds=Accepted[0].SourceRowIds.Reverse().ToArray()}],
            Quarantine.Reverse().ToArray());
        Assert.Equal(complete,reordered);
        Assert.NotEqual(complete[0].EvidenceSha256,Build(Request,Input,Accepted,[Quarantine[0]])[0].EvidenceSha256);
        Assert.All(complete,x=>Assert.Equal(64,x.EvidenceSha256.Length));
    }

    [Fact]
    public void Invalid_fictional_report_scope_is_rejected()
    {
        Assert.Throws<ArgumentException>(()=>Source.Build("LIVE","demo-executive",Jan,Request,Input,Accepted,Quarantine));
        Assert.Throws<ArgumentException>(()=>Source.Build("PAPER_DEMO","external",Jan,Request,Input,Accepted,Quarantine));
        Assert.Throws<ArgumentException>(()=>Source.Build("PAPER_DEMO","demo-executive",new Window(Jan.EndExclusive,Jan.EndExclusive),Request,Input,Accepted,Quarantine));
        Assert.Throws<ArgumentException>(()=>Build(Request with{SyntheticMode=false},Input,Accepted,Quarantine));
    }

    [Fact]
    public void Existing_operations_preview_reconciles_batch_counts_and_explicit_zero_in_two_months()
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,2,[Category.Operations]));
        Assert.NotNull(preview.Package.Zip);
        Assert.Equal(38,preview.Metrics.Count);
        Assert.Contains(preview.Metrics,m=>m.Period==Jan&&m.Name=="demo-batch-input-rows"&&m.Value=="4");
        Assert.Contains(preview.Metrics,m=>m.Period==Jan&&m.Name=="demo-batch-duplicate-rows"&&m.Value=="1");
        Assert.Contains(preview.Metrics,m=>m.Period==Jan&&m.Name=="demo-batch-quarantine-receipts"&&m.Value=="2");
        Assert.Contains(preview.Metrics,m=>m.Period.StartInclusive==new DateOnly(2028,2,1)&&m.Name=="demo-batch-input-rows"&&m.Value=="2");
        Assert.Contains(preview.Metrics,m=>m.Period.StartInclusive==new DateOnly(2028,2,1)&&m.Name=="demo-batch-quarantine-receipts"&&m.Value=="0");
        Assert.False(preview.Package.RealDataVerified);
        Assert.False(preview.Package.TradingAuthorized);
        Assert.False(preview.ReportDelivered);
    }
}