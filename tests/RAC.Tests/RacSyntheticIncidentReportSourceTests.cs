using System.IO.Compression;
using RAC.Application;
using Source=RAC.Application.RacSyntheticIncidentReportSource;
using Interval=RAC.Application.RacSyntheticCrisisIntervalSummary.Interval;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacExecutiveReportPeriods;

namespace RAC.Tests;

public sealed class RacSyntheticIncidentReportSourceTests
{
    private static readonly Window Window=new(new(2028,2,1),new(2028,2,3));
    private static Source.Day[] Days()=>[
        new(new(2028,2,1),[new("DEMO-A",0,7200,3600),new("DEMO-B",3600,10800,7200)]),
        new(new(2028,2,2),[new("DEMO-C",0,3600,3600)])];
    private static IReadOnlyList<RacSyntheticExecutiveReportReconciliation.SourceRow> Build(Source.Day[] days)=>
        Source.Build("PAPER_DEMO","demo-executive",Window,days);
    [Fact]
    public void Computes_count_union_overlap_peak_and_target_exceedances()
    {
        var rows=Build(Days()).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(3m,rows["demo-incidents"]);
        Assert.Equal(4m,rows["demo-unavailable-hours"]);
        Assert.Equal(1m,rows["demo-concurrent-hours"]);
        Assert.Equal(2m,rows["demo-peak-incidents"]);
        Assert.Equal(1m,rows["demo-target-exceedances"]);
    }
    [Fact]
    public void Empty_days_are_explicit_known_zero_and_not_missing()
    {
        var rows=Build([new(new(2028,2,1),[]),new(new(2028,2,2),[])]);
        Assert.Equal(5,rows.Count);
        Assert.All(rows,row=>Assert.Equal(0m,row.Value));
    }
    [Fact]
    public void Missing_days_do_not_become_zero_and_duplicates_are_rejected()
    {
        var days=Days();
        Assert.Throws<ArgumentException>(()=>Build([days[0]]));
        Assert.Throws<ArgumentException>(()=>Build([days[0],days[0]]));
        Assert.Throws<ArgumentException>(()=>Build([days[0],days[1] with { Date=new(2028,2,3) }]));
        Assert.Throws<ArgumentException>(()=>Build([days[0],days[1] with { Intervals=[new("DEMO-A",0,10,10)] }]));
    }
    [Fact]
    public void Source_is_canonical_and_changes_when_interval_evidence_changes()
    {
        var days=Days();
        var a=Build(days);
        var b=Build([days[1],days[0] with { Intervals=days[0].Intervals.Reverse().ToArray() }]);
        Assert.Equal(a,b);
        var c=Build([days[0],days[1] with { Intervals=[new("DEMO-C",20,3620,3600)] }]);
        Assert.Equal(a.Select(x=>x.Value),c.Select(x=>x.Value));
        Assert.NotEqual(a[0].EvidenceSha256,c[0].EvidenceSha256);
    }
    [Fact]
    public void Portal_incident_selection_exports_all_five_metrics_per_month()
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,2,[Category.Incidents]));
        Assert.NotNull(preview.Package.Zip);
        using var zip=new ZipArchive(new MemoryStream(preview.Package.Zip),ZipArchiveMode.Read);
        using var reader=new StreamReader(zip.GetEntry("executive-series-demo.csv")!.Open());
        var rows=reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x=>x.Split(',')).ToArray();
        Assert.Equal(10,rows.Length);
        Assert.Contains(rows,r=>r[2]=="2028-01-01"&&r[5]=="demo-unavailable-hours"&&r[7]=="2");
        Assert.Contains(rows,r=>r[2]=="2028-01-01"&&r[5]=="demo-target-exceedances"&&r[7]=="1");
        Assert.All(rows.Where(r=>r[2]=="2028-02-01"),r=>Assert.Equal("0",r[7]));
        Assert.False(preview.Package.RealDataVerified);
        Assert.False(preview.Package.TradingAuthorized);
    }
}
