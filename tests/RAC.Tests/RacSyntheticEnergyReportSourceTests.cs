using System.IO.Compression;
using RAC.Application;
using Source=RAC.Application.RacSyntheticEnergyReportSource;
using Observation=RAC.Application.RacSyntheticEnergyCost.Observation;
using static RAC.Application.RacCorporateCostAttribution;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;

namespace RAC.Tests;

public sealed class RacSyntheticEnergyReportSourceTests
{
    private static readonly Window Window=new(new(2028,2,1),new(2028,3,1));
    private static readonly Recipient A=new("demo-a","demo-model"),B=new("demo-b","demo-model");
    private static Observation First()=>new("demo-energy-a","demo-meter-a",250m,4m,.805m,[new(A,1),new(B,1)]);
    private static Observation Second()=>new("demo-energy-b","demo-meter-b",500m,2m,1m,[new(B,1)]);
    private static IReadOnlyList<RacSyntheticExecutiveReportReconciliation.SourceRow> Build(Recipient[] roster,params Observation[] rows)=>
        Source.Build("PAPER_DEMO","demo-executive",Window,roster,rows);
    [Fact]
    public void Estimates_energy_cost_and_coverage_from_existing_exact_cent_attribution()
    {
        var rows=Build([A,B],First(),Second()).ToDictionary(x=>x.Metric.Name);
        Assert.Equal(2m,rows["demo-estimated-kwh"].Value);
        Assert.Equal("KWH",rows["demo-estimated-kwh"].Metric.Unit);
        Assert.Equal(1.81m,rows["demo-estimated-energy-cost"].Value);
        Assert.Equal(2m,rows["demo-energy-meter-lines"].Value);
        Assert.Equal(2m,rows["demo-energy-covered-recipients"].Value);
        Assert.Equal(2m,rows["demo-energy-roster-recipients"].Value);
    }
    [Fact]
    public void Zero_cost_does_not_imply_complete_recipient_coverage()
    {
        var rows=Build([A,B],First() with {Wattage=0m,Shares=[new(A,1)]}).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(0m,rows["demo-estimated-energy-cost"]);
        Assert.Equal(1m,rows["demo-energy-covered-recipients"]);
        Assert.Equal(2m,rows["demo-energy-roster-recipients"]);
    }
    [Fact]
    public void Missing_readings_duplicate_meter_and_nonfictional_labels_do_not_produce_source()
    {
        Assert.Throws<ArgumentException>(()=>Build([A,B]));
        Assert.Throws<ArgumentException>(()=>Build([A,B],First() with {Hours=null}));
        Assert.Throws<ArgumentException>(()=>Build([A,B],First(),Second() with {SourceKey=First().SourceKey}));
        Assert.Throws<ArgumentException>(()=>Build([A,B],First() with {Id="other"}));
        Assert.Throws<ArgumentException>(()=>Build([A,new("other","demo-model")],First()));
    }
    [Fact]
    public void Presentation_order_does_not_change_evidence_digest()
    {
        var a=Build([A,B],First(),Second());
        var b=Build([B,A],Second(),First() with {Shares=First().Shares.Reverse().ToArray()});
        Assert.Equal(a,b);
        var c=Build([A,B],First() with {Wattage=500m,Hours=2m},Second());
        Assert.Equal(a.Select(x=>x.Value),c.Select(x=>x.Value));
        Assert.NotEqual(a[0].EvidenceSha256,c[0].EvidenceSha256);
    }
    [Fact]
    public void Portal_cost_selection_contains_estimate_and_coverage_separate_from_declared_cost()
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,2,[Category.Costs]));
        Assert.NotNull(preview.Package.Zip);
        using var zip=new ZipArchive(new MemoryStream(preview.Package.Zip),ZipArchiveMode.Read);
        using var reader=new StreamReader(zip.GetEntry("executive-series-demo.csv")!.Open());
        var rows=reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x=>x.Split(',')).ToArray();
        Assert.Equal(12,rows.Length);
        Assert.Contains(rows,r=>r[2]=="2028-02-01"&&r[5]=="demo-estimated-energy-cost"&&r[7]=="1.81");
        Assert.Contains(rows,r=>r[2]=="2028-02-01"&&r[5]=="demo-cost"&&r[7]=="98.76");
        Assert.Contains(rows,r=>r[2]=="2028-01-01"&&r[5]=="demo-energy-covered-recipients"&&r[7]=="1");
        Assert.False(preview.Package.RealDataVerified);
        Assert.False(preview.Package.TradingAuthorized);
    }
}
