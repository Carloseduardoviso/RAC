using System.IO.Compression;
using System.Text.Json;
using RAC.Application;

namespace RAC.Tests;

public sealed class RacSyntheticExecutiveReportDemoTests
{
    [Fact]
    public void Fixed_portal_demo_builds_the_actual_four_formats()
    {
        var result = RacSyntheticExecutiveReportDemo.Build();
        Assert.Equal("DECLARED_PACKAGE_ONLY", result.Status);
        Assert.NotNull(result.Zip);
        using var zip = new ZipArchive(new MemoryStream(result.Zip), ZipArchiveMode.Read);
        Assert.Equal(5, zip.Entries.Count);
        using var manifest = JsonDocument.Parse(zip.GetEntry("manifest.json")!.Open());
        Assert.Equal("PAPER_DEMO",manifest.RootElement.GetProperty("environment").GetString());
        Assert.Equal("demo-executive",manifest.RootElement.GetProperty("portfolio").GetString());
        Assert.Equal(result.EvidenceSha256,manifest.RootElement.GetProperty("evidenceSha256").GetString());
        Assert.False(result.RealDataVerified);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.ReportDelivered);
    }

    [Theory]
    [InlineData("2028-01-01", "Operations", "demo-count", "4")]
    [InlineData("2028-02-01", "Operations", "demo-count", "0")]
    [InlineData("2028-01-01", "Costs", "demo-cost", "123.45")]
    [InlineData("2028-02-01", "Costs", "demo-cost", "98.76")]
    [InlineData("2028-01-01", "Risks", "demo-risk-reviews", "3")]
    [InlineData("2028-02-01", "Incidents", "demo-incidents", "0")]
    [InlineData("2028-01-01", "Strategies", "demo-strategy-reviews", "2")]
    [InlineData("2028-02-01", "Learning", "demo-learning-hours", "4.5")]
    [InlineData("2028-01-01", "Assets", "demo-assets-reviewed", "5")]
    [InlineData("2028-02-01", "Distributions", "demo-distributions", "12.75")]
    [InlineData("2028-01-01", "Goals", "demo-goals-reviewed", "2")]
    [InlineData("2028-02-01", "Taxes", "demo-tax-estimate", "3.25")]
    public void Portal_csv_contains_the_expected_fictional_metric(string start, string category, string metric, string value)
    {
        Assert.Contains(ReadDemoCsv(), row => row[2]==start && row[4]==category && row[5]==metric && row[7]==value);
    }

    [Fact]
    public void Portal_csv_covers_every_category_and_continuity_metrics_per_closed_month()
    {
        var fields = ReadDemoCsv();
        var categories = Enum.GetNames<RacSyntheticExecutiveReport.Category>().OrderBy(x=>x).ToArray();
        Assert.Equal(176, fields.Length);
        Assert.Equal(2, fields.Select(x=>x[2]).Distinct().Count());
        foreach (var month in fields.GroupBy(x=>x[2]))
        {
            Assert.Equal(categories, month.Select(x=>x[4]).Distinct().OrderBy(x=>x).ToArray());
            Assert.Equal(5,month.Count(row=>row[4]=="Incidents"));
            Assert.Equal(29,month.Count(row=>row[4]=="Operations"));
            Assert.Equal(9,month.Count(row=>row[4]=="Risks"));
            Assert.Equal(6,month.Count(row=>row[4]=="Costs"));
            Assert.Equal(19,month.Count(row=>row[4]=="Learning"));
            Assert.Equal(16,month.Count(row=>row[4]=="Goals"));
            Assert.All(month, row => Assert.Equal(64,row[8].Length));
        }
    }

    private static string[][] ReadDemoCsv()
    {
        using var zip = new ZipArchive(new MemoryStream(RacSyntheticExecutiveReportDemo.Build().Zip!), ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("executive-series-demo.csv")!.Open());
        return reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries).Skip(1)
            .Select(line=>line.Split(',')).ToArray();
    }

    [Fact]
    public void Fixed_portal_demo_is_repeatable_without_runtime_dependencies()
    {
        Assert.Equal(RacSyntheticExecutiveReportDemo.Build().Zip, RacSyntheticExecutiveReportDemo.Build().Zip);
    }
}