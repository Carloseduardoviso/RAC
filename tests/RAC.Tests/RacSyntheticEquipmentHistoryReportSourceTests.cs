using RAC.Application;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;
using Source=RAC.Application.RacSyntheticEquipmentHistoryReportSource;

namespace RAC.Tests;

public sealed class RacSyntheticEquipmentHistoryReportSourceTests
{
    private static readonly Window Jan=new(new(2028,1,1),new(2028,2,1));
    private const string Equipment="demo-equipment-a";
    private static readonly Source.Sample A=new(new(2028,1,1,0,0,0,TimeSpan.Zero),0m,40m,60m);
    private static readonly Source.Sample B=new(new(2028,1,15,0,0,0,TimeSpan.Zero),100m,null,70m);
    private static readonly Source.Sample C=new(new(2028,1,31,0,0,0,TimeSpan.Zero),50m,20m,null);
    private static IReadOnlyList<RacSyntheticExecutiveReportReconciliation.SourceRow> Build(params Source.Sample[] samples)=>
        Source.Build("PAPER_DEMO","demo-executive",Jan,Equipment,samples);

    [Fact]
    public void Describes_known_sample_means_and_unknown_counts_for_three_device_metrics_only()
    {
        var rows=Build(A,B,C).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(10,rows.Count);
        Assert.Equal(3m,rows["demo-equipment-samples"]);
        Assert.Equal(3m,rows["demo-equipment-cpu-known"]);
        Assert.Equal(0m,rows["demo-equipment-cpu-unknown"]);
        Assert.Equal(50m,rows["demo-equipment-cpu-mean"]);
        Assert.Equal(2m,rows["demo-equipment-ram-known"]);
        Assert.Equal(1m,rows["demo-equipment-ram-unknown"]);
        Assert.Equal(30m,rows["demo-equipment-ram-mean"]);
        Assert.Equal(2m,rows["demo-equipment-storage-known"]);
        Assert.Equal(1m,rows["demo-equipment-storage-unknown"]);
        Assert.Equal(65m,rows["demo-equipment-storage-mean"]);
        Assert.All(Build(A,B,C),x=>Assert.True(x.Metric.Unit is "COUNT" or "PERCENT"));
    }

    [Fact]
    public void Known_zero_is_not_unknown_and_empty_window_has_no_mean()
    {
        var known=Build(A with{RamPercent=0m,StoragePercent=null}).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(0m,known["demo-equipment-cpu-mean"]);
        Assert.Equal(0m,known["demo-equipment-ram-mean"]);
        Assert.Null(known["demo-equipment-storage-mean"]);
        Assert.Equal(1m,known["demo-equipment-storage-unknown"]);
        var empty=Build().ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(0m,empty["demo-equipment-samples"]);
        Assert.Null(empty["demo-equipment-cpu-mean"]);
        Assert.Null(empty["demo-equipment-ram-mean"]);
        Assert.Null(empty["demo-equipment-storage-mean"]);
    }

    [Fact]
    public void Unknown_average_does_not_allow_complete_report_export()
    {
        var source=Build(A with{StoragePercent=null});
        var request=new RacSyntheticExecutiveReportSeries.Request("SYNTHETIC_ONLY","PAPER_DEMO","demo-executive",
            Cadence.Monthly,new(2028,2,15),1,Source.Metrics);
        var review=source.Select(x=>x with{Value=x.Value??0m,EvidenceSha256=new string('A',64)}).ToArray();
        var result=RacSyntheticExecutiveReportReconciliation.Build(request,source,review);
        Assert.Null(result.Package.Zip);
        Assert.Empty(result.Accepted);
        Assert.Contains(result.Findings,x=>x.StartsWith("UNKNOWN_VALUE:demo-equipment-storage-mean",StringComparison.Ordinal));
    }

    [Fact]
    public void Canonical_evidence_binds_device_window_samples_and_timestamps()
    {
        Assert.Equal(Build(A,B,C),Build(C,B,A));
        Assert.NotEqual(Build(A)[0].EvidenceSha256,Build(A with{ObservedUtc=A.ObservedUtc.AddMinutes(1)})[0].EvidenceSha256);
        Assert.NotEqual(Build(A)[0].EvidenceSha256,Build(A with{CpuPercent=1m})[0].EvidenceSha256);
        Assert.NotEqual(Build(A)[0].EvidenceSha256,Source.Build("PAPER_DEMO","demo-executive",Jan,"demo-equipment-b",[A])[0].EvidenceSha256);
        Assert.All(Build(A),r=>Assert.Equal(64,r.EvidenceSha256.Length));
    }

    [Fact]
    public void Rejects_outside_half_open_window_invalid_percentage_nonfictional_scope_and_duplicate()
    {
        Assert.Throws<ArgumentException>(()=>Build(A,A));
        Assert.Throws<ArgumentException>(()=>Build(A with{ObservedUtc=A.ObservedUtc.AddSeconds(-1)}));
        Assert.Throws<ArgumentException>(()=>Build(A with{ObservedUtc=new(2028,2,1,0,0,0,TimeSpan.Zero)}));
        Assert.Throws<ArgumentException>(()=>Build(A with{ObservedUtc=A.ObservedUtc.ToOffset(TimeSpan.FromHours(1))}));
        Assert.Throws<ArgumentException>(()=>Build(A with{CpuPercent=101m}));
        Assert.Throws<ArgumentException>(()=>Build(A with{RamPercent=-1m}));
        Assert.Throws<ArgumentException>(()=>Source.Build("LIVE","demo-executive",Jan,Equipment,[A]));
        Assert.Throws<ArgumentException>(()=>Source.Build("PAPER_DEMO","demo-executive",Jan,"real-equipment",[A]));
    }

    [Fact]
    public void Existing_operations_preview_reports_two_fictional_windows_without_acting()
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,2,[Category.Operations]));
        Assert.NotNull(preview.Package.Zip);
        Assert.Equal(58,preview.Metrics.Count);
        Assert.Contains(preview.Metrics,m=>m.Period==Jan&&m.Name=="demo-equipment-cpu-mean"&&m.Value=="50");
        Assert.Contains(preview.Metrics,m=>m.Period==Jan&&m.Name=="demo-equipment-ram-unknown"&&m.Value=="1");
        Assert.Contains(preview.Metrics,m=>m.Period.StartInclusive==new DateOnly(2028,2,1)&&m.Name=="demo-equipment-cpu-mean"&&m.Value=="0");
        Assert.Contains(preview.Metrics,m=>m.Period.StartInclusive==new DateOnly(2028,2,1)&&m.Name=="demo-equipment-storage-unknown"&&m.Value=="0");
        Assert.False(preview.Package.RealDataVerified);
        Assert.False(preview.Package.TradingAuthorized);
        Assert.False(preview.ReportDelivered);
    }
}