using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacExecutiveReportPeriods;

namespace RAC.Tests;

public sealed class RacSyntheticExecutiveReportPackageTests
{
    private static readonly MetricKey Cost = new(Category.Costs, "demo-cost", "BRL");
    private static readonly MetricKey Count = new(Category.Operations, "demo-count", "COUNT");
    private static readonly Window January = new(new(2028,1,1),new(2028,2,1));
    private static readonly Window February = new(new(2028,2,1),new(2028,3,1));
    private static RacSyntheticExecutiveReportSeries.Request Plan() =>
        new("SYNTHETIC_ONLY","PAPER_DEMO","demo-executive",Cadence.Monthly,new(2028,3,20),2,[Cost,Count]);
    private static Observation[] Rows() =>
    [
        new("PAPER_DEMO","demo-executive",January,Cost,123.45m,true,new('A',64)),
        new("PAPER_DEMO","demo-executive",January,Count,4m,true,new('B',64)),
        new("PAPER_DEMO","demo-executive",February,Cost,98.76m,true,new('C',64)),
        new("PAPER_DEMO","demo-executive",February,Count,0m,true,new('D',64))
    ];
    private static byte[] Read(ZipArchive zip,string name)
    {
        using var stream = zip.GetEntry(name)!.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }
    [Fact]
    public void Package_contains_the_actual_four_consistent_exports_and_manifest()
    {
        var result = RacSyntheticExecutiveReportPackage.Build(Plan(),Rows());
        Assert.Equal("DECLARED_PACKAGE_ONLY",result.Status);
        using var zip = new ZipArchive(new MemoryStream(result.Zip!),ZipArchiveMode.Read);
        Assert.Equal(5,zip.Entries.Count);
        Assert.Equal(Encoding.UTF8.GetBytes(RacSyntheticExecutiveReportSeries.Build(Plan(),Rows()).Csv!),Read(zip,"executive-series-demo.csv"));
        Assert.Equal(RacSyntheticExecutiveReportWorkbook.Build(Plan(),Rows()).Xlsx,Read(zip,"executive-series-demo.xlsx"));
        Assert.Equal(RacSyntheticExecutiveReportPdf.Build(Plan(),Rows()).Pdf,Read(zip,"executive-series-demo.pdf"));
        var html=Encoding.UTF8.GetString(Read(zip,"executive-series-demo.html"));
        Assert.Contains(result.EvidenceSha256,html);
        foreach(var name in new[]{"csv","xlsx","pdf"})
            Assert.Contains("href=\"executive-series-demo."+name+"\"",html);
    }
    [Fact]
    public void Manifest_identifies_exact_bytes_and_declared_scope()
    {
        var result=RacSyntheticExecutiveReportPackage.Build(Plan(),Rows());
        using var zip=new ZipArchive(new MemoryStream(result.Zip!),ZipArchiveMode.Read);
        using var doc=JsonDocument.Parse(Read(zip,"manifest.json"));
        Assert.Equal(result.EvidenceSha256,doc.RootElement.GetProperty("evidenceSha256").GetString());
        Assert.Equal("PAPER_DEMO",doc.RootElement.GetProperty("environment").GetString());
        Assert.Equal("demo-executive",doc.RootElement.GetProperty("portfolio").GetString());
        Assert.Equal(4,doc.RootElement.GetProperty("files").GetArrayLength());
        foreach(var file in doc.RootElement.GetProperty("files").EnumerateArray())
        {
            var bytes=Read(zip,file.GetProperty("name").GetString()!);
            Assert.Equal(bytes.Length,file.GetProperty("bytes").GetInt32());
            Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)),file.GetProperty("sha256").GetString());
        }
    }
    [Fact]
    public void Incomplete_series_withholds_the_entire_package()
    {
        var result=RacSyntheticExecutiveReportPackage.Build(Plan(),Rows()[..3]);
        Assert.Equal("EVIDENCE_INCOMPLETE",result.Status);
        Assert.Null(result.Zip);
        Assert.False(result.ReportDelivered);
    }
    [Fact]
    public void Package_is_repeatable_for_equivalent_series()
    {
        var a=RacSyntheticExecutiveReportPackage.Build(Plan(),Rows());
        var b=RacSyntheticExecutiveReportPackage.Build(Plan() with {Expected=[Count,Cost]},Rows().Reverse().ToArray());
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        Assert.Equal(a.Zip,b.Zip);
    }
    [Fact]
    public void Offline_package_never_claims_real_data_or_delivery()
    {
        var result=RacSyntheticExecutiveReportPackage.Build(Plan(),Rows());
        Assert.False(result.RealDataVerified);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.ReportDelivered);
    }
}