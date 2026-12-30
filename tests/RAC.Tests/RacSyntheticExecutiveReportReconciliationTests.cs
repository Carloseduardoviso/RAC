using System.IO.Compression;
using System.Text;
using RAC.Application;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacExecutiveReportPeriods;

namespace RAC.Tests;

public sealed class RacSyntheticExecutiveReportReconciliationTests
{
    private static readonly MetricKey Cost = new(Category.Costs,"demo-cost","BRL");
    private static readonly MetricKey Count = new(Category.Operations,"demo-count","COUNT");
    private static readonly Window Jan = new(new(2028,1,1),new(2028,2,1));
    private static RacSyntheticExecutiveReportSeries.Request Plan() =>
        new("SYNTHETIC_ONLY","PAPER_DEMO","demo-executive",Cadence.Monthly,new(2028,2,20),1,[Cost,Count]);
    private static RacSyntheticExecutiveReportReconciliation.SourceRow[] Rows(char digest) =>
    [
        new("PAPER_DEMO","demo-executive",Jan,Cost,123.45m,new(digest,64)),
        new("PAPER_DEMO","demo-executive",Jan,Count,0m,new(digest,64))
    ];
    [Fact]
    public void Agreement_builds_package_with_zero_preserved()
    {
        var r=RacSyntheticExecutiveReportReconciliation.Build(Plan(),Rows('A'),Rows('B'));
        Assert.Empty(r.Findings);
        Assert.NotNull(r.Package.Zip);
        using var z=new ZipArchive(new MemoryStream(r.Package.Zip),ZipArchiveMode.Read);
        using var reader=new StreamReader(z.GetEntry("executive-series-demo.csv")!.Open(),Encoding.UTF8);
        var csv=reader.ReadToEnd();
        Assert.Contains(",demo-cost,BRL,123.45,",csv);
        Assert.Contains(",demo-count,COUNT,0,",csv);
        Assert.False(r.Package.RealDataVerified);
    }
    [Fact]
    public void Different_values_withhold_whole_package()
    {
        var review=Rows('B');review[0]=review[0] with {Value=123.46m};
        var r=RacSyntheticExecutiveReportReconciliation.Build(Plan(),Rows('A'),review);
        Assert.Contains("VALUE_MISMATCH:demo-cost:2028-01-01",r.Findings);
        Assert.Null(r.Package.Zip);
    }
    [Fact]
    public void Missing_and_unknown_are_not_zero()
    {
        var review=Rows('B');review[0]=review[0] with {Value=null};
        var a=RacSyntheticExecutiveReportReconciliation.Build(Plan(),Rows('A'),review[..1]);
        Assert.Contains("UNKNOWN_VALUE:demo-cost:2028-01-01",a.Findings);
        Assert.Contains("MISSING_SOURCE:demo-count:2028-01-01",a.Findings);
        Assert.Null(a.Package.Zip);
    }
    [Fact]
    public void Repeated_source_rows_do_not_count_as_second_evidence()
    {
        var primary=Rows('A');
        var r=RacSyntheticExecutiveReportReconciliation.Build(Plan(),[primary[0],primary[0],primary[1]],Rows('B'));
        Assert.Contains("DUPLICATE_SOURCE:demo-cost:2028-01-01",r.Findings);
        Assert.Null(r.Package.Zip);
    }
    [Fact]
    public void Documentary_identity_depends_on_both_sources_and_not_input_order()
    {
        var a=RacSyntheticExecutiveReportReconciliation.Build(Plan(),Rows('A'),Rows('B'));
        var b=RacSyntheticExecutiveReportReconciliation.Build(Plan(),Rows('A').Reverse().ToArray(),Rows('B').Reverse().ToArray());
        var c=RacSyntheticExecutiveReportReconciliation.Build(Plan(),Rows('A'),Rows('C'));
        Assert.Equal(a.Package.Zip,b.Package.Zip);
        Assert.NotEqual(a.Package.EvidenceSha256,c.Package.EvidenceSha256);
    }
}