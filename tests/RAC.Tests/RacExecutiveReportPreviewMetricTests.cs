using System.IO.Compression;
using RAC.Application;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacExecutiveReportPeriods;

namespace RAC.Tests;

public sealed class RacExecutiveReportPreviewMetricTests
{
    [Fact]
    public void Metrics_match_every_exported_csv_row_exactly()
    {
        var result=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,2,Enum.GetValues<Category>()));
        Assert.NotNull(result.Package.Zip);
        Assert.Equal(166,result.Metrics.Count);
        using var zip=new ZipArchive(new MemoryStream(result.Package.Zip),ZipArchiveMode.Read);
        using var reader=new StreamReader(zip.GetEntry("executive-series-demo.csv")!.Open());
        var csv=reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x=>x.Split(',')).ToArray();
        Assert.Equal(csv.Select(r=>string.Join(",",r.Skip(2))),result.Metrics.Select(m=>
            string.Join(",",m.Period.StartInclusive.ToString("yyyy-MM-dd"),m.Period.EndExclusive.ToString("yyyy-MM-dd"),
                m.Category,m.Name,m.Unit,m.Value,m.EvidenceSha256)));
    }
    [Fact]
    public void Metrics_respect_exact_category_and_closed_window_selection()
    {
        var result=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,1,[Category.Costs]));
        Assert.Equal(6,result.Metrics.Count);
        Assert.All(result.Metrics,m=>{
            Assert.Equal("Costs",m.Category);
            Assert.Equal(new Window(new(2028,2,1),new(2028,3,1)),m.Period);
        });
        Assert.Equal("1.81",result.Metrics.Single(m=>m.Name=="demo-estimated-energy-cost").Value);
    }
    [Fact]
    public void Incomplete_selection_exposes_no_partial_metrics()
    {
        var result=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,3,[Category.Costs]));
        Assert.Null(result.Package.Zip);
        Assert.Empty(result.Metrics);
        Assert.Single(result.MissingPeriods);
    }
    [Fact]
    public void Missing_weekly_source_exposes_no_metrics()
    {
        var result=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Weekly,1,[Category.Learning]));
        Assert.Null(result.Package.Zip);
        Assert.Empty(result.Metrics);
    }
    [Fact]
    public void Metrics_are_repeatable_and_include_evidence_without_claiming_real_data()
    {
        var selection=new RacSyntheticExecutiveReportPreferences.Selection(Cadence.Monthly,1,[Category.Goals]);
        var a=RacSyntheticExecutiveReportDemo.Preview(selection);
        var b=RacSyntheticExecutiveReportDemo.Preview(selection);
        Assert.Equal(a.Metrics,b.Metrics);
        Assert.All(a.Metrics,m=>Assert.Equal(64,m.EvidenceSha256.Length));
        Assert.False(a.Package.RealDataVerified);
        Assert.False(a.Package.TradingAuthorized);
    }
}
