using System.IO.Compression;
using System.Xml.Linq;
using RAC.Application;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacExecutiveReportPeriods;

namespace RAC.Tests;

public sealed class RacSyntheticExecutiveReportWorkbookTests
{
    private static readonly XNamespace Spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly MetricKey Cost = new(Category.Costs, "demo-cost", "BRL");
    private static readonly MetricKey Count = new(Category.Operations, "demo-count", "COUNT");
    private static readonly Window January = new(new(2028, 1, 1), new(2028, 2, 1));
    private static readonly Window February = new(new(2028, 2, 1), new(2028, 3, 1));
    private static RacSyntheticExecutiveReportSeries.Request Plan() =>
        new("SYNTHETIC_ONLY", "PAPER_DEMO", "demo-executive", Cadence.Monthly, new(2028, 3, 20), 2, [Cost, Count]);
    private static Observation[] Rows() =>
    [
        new("PAPER_DEMO", "demo-executive", January, Cost, 123.45m, true, new('A',64)),
        new("PAPER_DEMO", "demo-executive", January, Count, 4m, true, new('B',64)),
        new("PAPER_DEMO", "demo-executive", February, Cost, 98.76m, true, new('C',64)),
        new("PAPER_DEMO", "demo-executive", February, Count, 0m, true, new('D',64))
    ];
    private static XDocument Part(ZipArchive zip, string name)
    {
        using var stream = Assert.IsType<ZipArchiveEntry>(zip.GetEntry(name)).Open();
        return XDocument.Load(stream);
    }
    private static XElement Cell(XDocument sheet, string address) =>
        Assert.Single(sheet.Descendants(Spreadsheet + "c"), x => (string?)x.Attribute("r") == address);

    [Fact]
    public void Workbook_has_valid_package_parts_and_all_period_rows()
    {
        var report = RacSyntheticExecutiveReportWorkbook.Build(Plan(), Rows());
        Assert.Equal("DECLARED_WORKBOOK_ONLY", report.Status);
        using var zip = new ZipArchive(new MemoryStream(report.Xlsx!), ZipArchiveMode.Read);
        Assert.Equal(6, zip.Entries.Count);
        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        Assert.NotNull(zip.GetEntry("_rels/.rels"));
        Assert.NotNull(zip.GetEntry("xl/_rels/workbook.xml.rels"));
        var workbook = Part(zip, "xl/workbook.xml");
        Assert.Equal(new[] {"Relatorios","Escopo"}, workbook.Descendants(Spreadsheet + "sheet").Select(x => (string?)x.Attribute("name")));
        var sheet = Part(zip, "xl/worksheets/sheet1.xml");
        Assert.Equal(5, sheet.Descendants(Spreadsheet + "row").Count());
        Assert.Equal("2028-01-01", Cell(sheet,"C2").Value);
        Assert.Equal("2028-03-01", Cell(sheet,"D5").Value);
        Assert.Equal("value_exact", Cell(sheet,"J1").Value);
        Assert.False(report.RealDataVerified);
        Assert.False(report.TradingAuthorized);
    }

    [Fact]
    public void Numeric_values_and_exact_text_are_preserved_currently()
    {
        var report = RacSyntheticExecutiveReportWorkbook.Build(Plan(), Rows());
        using var zip = new ZipArchive(new MemoryStream(report.Xlsx!), ZipArchiveMode.Read);
        var sheet = Part(zip,"xl/worksheets/sheet1.xml");
        Assert.Null(Cell(sheet,"H2").Attribute("t"));
        Assert.Equal("123.45", Cell(sheet,"H2").Value);
        Assert.Equal("0", Cell(sheet,"H5").Value);
        Assert.Equal("inlineStr", (string?)Cell(sheet,"J2").Attribute("t"));
        Assert.Equal("123.45", Cell(sheet,"J2").Value);
        Assert.Equal(new string('A',64), Cell(sheet,"I2").Value);
        var exact = 123456789.123456789m;
        var rows = Rows();
        var precise = RacSyntheticExecutiveReportWorkbook.Build(Plan(), [rows[0] with { Value = exact }, ..rows[1..]]);
        using var zip2 = new ZipArchive(new MemoryStream(precise.Xlsx!), ZipArchiveMode.Read);
        var sheet2 = Part(zip2,"xl/worksheets/sheet1.xml");
        Assert.Equal("inlineStr",(string?)Cell(sheet2,"H2").Attribute("t"));
        Assert.Equal("123456789.123456789",Cell(sheet2,"J2").Value);
    }

    [Fact]
    public void Incomplete_series_never_creates_a_partial_workbook()
    {
        var r = RacSyntheticExecutiveReportWorkbook.Build(Plan(), Rows()[..3]);
        Assert.Equal("EVIDENCE_INCOMPLETE",r.Status);
        Assert.Null(r.Xlsx);
        Assert.Contains("MISSING_METRIC:demo-count",r.Periods[1].Findings);
        Assert.False(r.ReportDelivered);
    }

    [Fact]
    public void Workbook_scope_contains_the_series_digest_without_formulas_or_external_links()
    {
        var r = RacSyntheticExecutiveReportWorkbook.Build(Plan(), Rows());
        using var zip = new ZipArchive(new MemoryStream(r.Xlsx!), ZipArchiveMode.Read);
        var sheet = Part(zip,"xl/worksheets/sheet1.xml");
        var scope = Part(zip,"xl/worksheets/sheet2.xml");
        Assert.Contains("Dados ficticios",scope.Root!.Value);
        Assert.Contains(r.EvidenceSha256,scope.Root.Value);
        Assert.Empty(sheet.Descendants(Spreadsheet + "f"));
        Assert.DoesNotContain(zip.Entries, x => x.FullName.Contains("externalLink",StringComparison.OrdinalIgnoreCase));
        Assert.Equal(RacSyntheticExecutiveReportSeries.Build(Plan(),Rows()).EvidenceSha256,r.EvidenceSha256);
    }

    [Fact]
    public void Workbook_is_deterministic_for_equivalent_input_ordering()
    {
        var a = RacSyntheticExecutiveReportWorkbook.Build(Plan(),Rows());
        var b = RacSyntheticExecutiveReportWorkbook.Build(Plan() with { Expected = [Count,Cost] }, Rows().Reverse().ToArray());
        Assert.Equal(a.Xlsx,b.Xlsx);
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
    }
}
