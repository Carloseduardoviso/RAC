using System.IO.Compression;
using RAC.Application;
using Source=RAC.Application.RacSyntheticDepartmentReportSource;
using Declaration=RAC.Application.RacSyntheticDepartmentPlanReview.Declaration;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;

namespace RAC.Tests;

public sealed class RacSyntheticDepartmentReportSourceTests
{
    private static readonly Window Window=new(new(2028,2,1),new(2028,3,1));
    private static readonly Declaration A=new("demo-a",10000,9000,5,4),B=new("demo-b",20000,25000,10,12);
    private static IReadOnlyList<RacSyntheticExecutiveReportReconciliation.SourceRow> Build(params Declaration[] rows)=>
        Source.Build("PAPER_DEMO","demo-executive",Window,rows);
    [Fact]
    public void Planned_observed_coverage_and_delivery_targets_are_separate()
    {
        var rows=Build(A,B).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(10,rows.Count);
        Assert.Equal(15m,rows["demo-department-planned-deliveries"]);
        Assert.Equal(16m,rows["demo-department-declared-deliveries"]);
        Assert.Equal(300m,rows["demo-department-planned-cost"]);
        Assert.Equal(340m,rows["demo-department-declared-cost"]);
        Assert.Equal(40m,rows["demo-department-cost-variance"]);
        Assert.Equal(2m,rows["demo-department-count"]);
        Assert.Equal(2m,rows["demo-department-cost-observations"]);
        Assert.Equal(2m,rows["demo-department-delivery-observations"]);
        Assert.Equal(1m,rows["demo-department-targets-met"]);
        Assert.Equal(1m,rows["demo-department-targets-below"]);
    }
    [Fact]
    public void Missing_observations_produce_unknown_totals_and_do_not_export_a_package()
    {
        var rows=Build(A,B with{DeclaredCostCents=null,DeclaredDeliveries=null});
        var values=rows.ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Null(values["demo-department-declared-cost"]);
        Assert.Null(values["demo-department-cost-variance"]);
        Assert.Null(values["demo-department-declared-deliveries"]);
        Assert.Equal(1m,values["demo-department-cost-observations"]);
        Assert.Equal(1m,values["demo-department-targets-below"]);
        Assert.Equal(0m,values["demo-department-targets-met"]);
        var request=new RacSyntheticExecutiveReportSeries.Request("SYNTHETIC_ONLY","PAPER_DEMO","demo-executive",
            Cadence.Monthly,new(2028,3,20),1,Source.Metrics);
        var review=rows.Select(x=>x with{EvidenceSha256=new string('A',64)}).ToArray();
        Assert.Null(RacSyntheticExecutiveReportReconciliation.Build(request,rows,review).Package.Zip);
    }
    [Fact]
    public void Explicit_zero_is_known_and_below_planned_target()
    {
        var rows=Build(A with {DeclaredCostCents=0,DeclaredDeliveries=0}).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(0m,rows["demo-department-declared-cost"]);
        Assert.Equal(-100m,rows["demo-department-cost-variance"]);
        Assert.Equal(0m,rows["demo-department-declared-deliveries"]);
        Assert.Equal(1m,rows["demo-department-targets-below"]);
    }
    [Fact]
    public void Rejects_missing_duplicate_or_nonfictional_inputs_and_canonicalizes_order()
    {
        Assert.Throws<ArgumentException>(()=>Build());
        Assert.Throws<ArgumentException>(()=>Build(A,A));
        Assert.Throws<ArgumentException>(()=>Build(A with {DepartmentId="real"}));
        Assert.Equal(Build(A,B),Build(B,A));
        Assert.NotEqual(Build(A,B)[0].EvidenceSha256,Build(A,B with{DeclaredDeliveries=11})[0].EvidenceSha256);
    }
    [Fact]
    public void Portal_goals_export_includes_department_plan_and_existing_goal_count()
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,2,[Category.Goals]));
        Assert.NotNull(preview.Package.Zip);
        using var zip=new ZipArchive(new MemoryStream(preview.Package.Zip),ZipArchiveMode.Read);
        using var reader=new StreamReader(zip.GetEntry("executive-series-demo.csv")!.Open());
        var rows=reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x=>x.Split(',')).ToArray();
        Assert.Equal(22,rows.Length);
        Assert.Contains(rows,r=>r[2]=="2028-01-01"&&r[5]=="demo-department-cost-variance"&&r[7]=="40");
        Assert.Contains(rows,r=>r[2]=="2028-02-01"&&r[5]=="demo-department-targets-met"&&r[7]=="2");
        Assert.Contains(rows,r=>r[2]=="2028-02-01"&&r[5]=="demo-goals-reviewed"&&r[7]=="1");
        Assert.False(preview.Package.RealDataVerified);
        Assert.False(preview.Package.TradingAuthorized);
    }
}
