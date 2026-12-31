using RAC.Application;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;
using Source=RAC.Application.RacSyntheticDepartmentDeliveryReportSource;

namespace RAC.Tests;

public sealed class RacSyntheticDepartmentDeliveryReportSourceTests
{
    private static readonly Window Jan=new(new(2028,1,1),new(2028,2,1));
    private static readonly Source.Demand A=new("demo-department-a","demo-demand-a",new(2027,12,20),2);
    private static readonly Source.Demand B=new("demo-department-b","demo-demand-b",new(2028,1,1),0);
    private static readonly Source.Receipt Receipt1=new(A.DepartmentId,A.DemandId,"demo-delivery-a1",new(2028,1,1));
    private static readonly Source.Receipt Receipt2=new(A.DepartmentId,A.DemandId,"demo-delivery-a2",new(2028,1,31));
    private static readonly Source.Coverage CoverA=new(A.DepartmentId,A.DemandId,[Receipt1.DeliveryId,Receipt2.DeliveryId]);
    private static readonly Source.Coverage CoverB=new(B.DepartmentId,B.DemandId,[]);
    private static IReadOnlyList<RacSyntheticExecutiveReportReconciliation.SourceRow> Build(
        IReadOnlyList<Source.Demand> demands,IReadOnlyList<Source.Coverage> coverage,IReadOnlyList<Source.Receipt> receipts)=>
        Source.Build("PAPER_DEMO","demo-executive",Jan,demands,coverage,receipts);

    [Fact]
    public void Independent_demands_and_linked_receipts_reconcile_with_explicit_coverage()
    {
        var rows=Build([A,B],[CoverA,CoverB],[Receipt1,Receipt2]).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(5,rows.Count);
        Assert.Equal(2m,rows["demo-demand-departments"]);
        Assert.Equal(2m,rows["demo-demand-declared-deliveries"]);
        Assert.Equal(2m,rows["demo-demand-covered-departments"]);
        Assert.Equal(0m,rows["demo-demand-unknown-departments"]);
        Assert.Equal(2m,rows["demo-demand-linked-deliveries"]);
        Assert.All(Build([A,B],[CoverA,CoverB],[Receipt1,Receipt2]),x=>Assert.Equal("COUNT",x.Metric.Unit));
    }

    [Fact]
    public void Explicit_empty_roster_is_zero_but_missing_or_mismatched_coverage_is_unknown()
    {
        Assert.Equal(0m,Build([B],[CoverB],[]).Single(x=>x.Metric.Name=="demo-demand-linked-deliveries").Value);
        var absent=Build([A,B],[CoverA],[Receipt1,Receipt2]).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(1m,absent["demo-demand-covered-departments"]);
        Assert.Equal(1m,absent["demo-demand-unknown-departments"]);
        Assert.Null(absent["demo-demand-linked-deliveries"]);
        var partial=Build([A,B],[CoverA,CoverB],[Receipt1]).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(1m,partial["demo-demand-covered-departments"]);
        Assert.Null(partial["demo-demand-linked-deliveries"]);
        Assert.Null(Build([A],[CoverA with{ExpectedDeliveryIds=[Receipt1.DeliveryId]}],[Receipt1,Receipt2])
            .Single(x=>x.Metric.Name=="demo-demand-linked-deliveries").Value);
    }

    [Fact]
    public void Incomplete_linkage_blocks_export_and_never_infers_demand_from_receipts()
    {
        var incomplete=Build([A,B],[CoverB],[]);
        Assert.Equal(2m,incomplete.Single(x=>x.Metric.Name=="demo-demand-declared-deliveries").Value);
        var request=new RacSyntheticExecutiveReportSeries.Request("SYNTHETIC_ONLY","PAPER_DEMO","demo-executive",
            Cadence.Monthly,new(2028,2,15),1,Source.Metrics);
        var review=incomplete.Select(x=>x with{Value=x.Value??0m,EvidenceSha256=new string('A',64)}).ToArray();
        var result=RacSyntheticExecutiveReportReconciliation.Build(request,incomplete,review);
        Assert.Null(result.Package.Zip);
        Assert.Empty(result.Accepted);
        Assert.Contains(result.Findings,x=>x.StartsWith("UNKNOWN_VALUE:demo-demand-linked-deliveries",StringComparison.Ordinal));
    }

    [Fact]
    public void Canonical_evidence_binds_demand_roster_and_receipt_dates_and_is_order_independent()
    {
        var original=Build([A,B],[CoverA,CoverB],[Receipt1,Receipt2]);
        Assert.Equal(original,Build([B,A],[CoverB,CoverA with{ExpectedDeliveryIds=[Receipt2.DeliveryId,Receipt1.DeliveryId]}],[Receipt2,Receipt1]));
        Assert.NotEqual(original[0].EvidenceSha256,Build([A with{PlannedDeliveries=3},B],[CoverA,CoverB],[Receipt1,Receipt2])[0].EvidenceSha256);
        Assert.NotEqual(original[0].EvidenceSha256,Build([A,B],[CoverA,CoverB],[Receipt1 with{RecordedOn=new(2028,1,2)},Receipt2])[0].EvidenceSha256);
        Assert.NotEqual(original[0].EvidenceSha256,Build([A,B],[CoverA],[Receipt1,Receipt2])[0].EvidenceSha256);
        Assert.All(original,x=>Assert.Equal(64,x.EvidenceSha256.Length));
    }

    [Fact]
    public void Duplicate_foreign_late_or_nonfictional_declarations_are_rejected()
    {
        Assert.Throws<ArgumentException>(()=>Build([A,A],[CoverA],[Receipt1]));
        Assert.Throws<ArgumentException>(()=>Build([A,B],[CoverA,CoverB],[Receipt1,Receipt1]));
        Assert.Throws<ArgumentException>(()=>Build([A,B],[CoverA,CoverA],[]));
        Assert.Throws<ArgumentException>(()=>Build([A,B],[CoverA with{ExpectedDeliveryIds=[Receipt1.DeliveryId,Receipt1.DeliveryId]}],[]));
        Assert.Throws<ArgumentException>(()=>Build([A,B],[CoverA],[Receipt1 with{DepartmentId=B.DepartmentId}]));
        Assert.Throws<ArgumentException>(()=>Build([A,B],[CoverA],[Receipt1 with{RecordedOn=Jan.EndExclusive}]));
        Assert.Throws<ArgumentException>(()=>Build([A with{DeclaredOn=Jan.StartInclusive.AddDays(1)}],[],[]));
        Assert.Throws<ArgumentException>(()=>Build([A with{DepartmentId="real-department-a"}],[],[]));
        Assert.Throws<ArgumentException>(()=>Source.Build("LIVE","demo-executive",Jan,[A],[CoverA],[Receipt1]));
    }

    [Fact]
    public void Existing_goals_preview_preserves_independent_demand_and_linked_records_in_two_months()
    {
        var result=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,2,[Category.Goals]));
        Assert.NotNull(result.Package.Zip);
        Assert.Equal(32,result.Metrics.Count);
        Assert.Contains(result.Metrics,m=>m.Period==Jan&&m.Name=="demo-demand-declared-deliveries"&&m.Value=="2");
        Assert.Contains(result.Metrics,m=>m.Period==Jan&&m.Name=="demo-demand-linked-deliveries"&&m.Value=="2");
        Assert.Contains(result.Metrics,m=>m.Period.StartInclusive==new DateOnly(2028,2,1)&&m.Name=="demo-demand-declared-deliveries"&&m.Value=="3");
        Assert.Contains(result.Metrics,m=>m.Period.StartInclusive==new DateOnly(2028,2,1)&&m.Name=="demo-demand-linked-deliveries"&&m.Value=="0");
        Assert.False(result.Package.RealDataVerified);
        Assert.False(result.Package.TradingAuthorized);
        Assert.False(result.ReportDelivered);
    }
}