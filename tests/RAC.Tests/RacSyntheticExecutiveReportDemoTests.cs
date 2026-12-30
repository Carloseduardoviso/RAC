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

    [Fact]
    public void Fixed_portal_demo_is_repeatable_without_runtime_dependencies()
    {
        Assert.Equal(RacSyntheticExecutiveReportDemo.Build().Zip, RacSyntheticExecutiveReportDemo.Build().Zip);
    }
}