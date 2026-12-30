using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using RAC.Application;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacExecutiveReportPeriods;

namespace RAC.Tests;

public sealed class RacSyntheticExecutiveReportPdfTests
{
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

    [Fact]
    public void Pdf_contains_scope_and_all_exact_values_from_closed_periods()
    {
        var report = RacSyntheticExecutiveReportPdf.Build(Plan(),Rows());
        Assert.Equal("DECLARED_PDF_ONLY",report.Status);
        var text = Encoding.ASCII.GetString(report.Pdf!);
        Assert.StartsWith("%PDF-1.4\n",text);
        Assert.EndsWith("%%EOF\n",text);
        Assert.Contains("Dados ficticios",text);
        Assert.Contains("PAPER_DEMO",text);
        Assert.Contains("demo-executive",text);
        Assert.Contains("2028-01-01",text);
        Assert.Contains("2028-03-01",text);
        Assert.Contains("123.45",text);
        Assert.Contains("98.76",text);
        Assert.Contains(report.EvidenceSha256,text);
        Assert.False(report.RealDataVerified);
        Assert.False(report.TradingAuthorized);
    }

    [Fact]
    public void Cross_reference_offsets_and_content_lengths_match_actual_bytes()
    {
        var report = RacSyntheticExecutiveReportPdf.Build(Plan(),Rows());
        var text = Encoding.ASCII.GetString(report.Pdf!);
        var match = Regex.Match(text, @"startxref\n([0-9]+)\n%%EOF\n$");
        Assert.True(match.Success);
        var offset = int.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture);
        Assert.StartsWith("xref\n",text[offset..]);
        var lines = text[offset..].Split('\n');
        var objectCount = int.Parse(lines[1].Split(' ')[1],CultureInfo.InvariantCulture);
        for (int i=1;i<objectCount;i++)
        {
            var position = int.Parse(lines[2+i].Split(' ')[0],CultureInfo.InvariantCulture);
            Assert.StartsWith(i.ToString(CultureInfo.InvariantCulture)+" 0 obj\n",text[position..]);
        }
        var streams = Regex.Matches(text,@"<< /Length ([0-9]+) >>\nstream\n([\s\S]*?)endstream");
        Assert.Equal(report.PageCount,streams.Count);
        foreach (Match stream in streams)
            Assert.Equal(int.Parse(stream.Groups[1].Value,CultureInfo.InvariantCulture),
                Encoding.ASCII.GetByteCount(stream.Groups[2].Value));
    }

    [Fact]
    public void Larger_report_is_paginated_and_contains_last_metric()
    {
        var metrics=Enumerable.Range(0,35).Select(i=>new MetricKey(Category.Operations,$"demo-metric-{i:D2}","COUNT")).ToArray();
        var rows=new[]{January,February}.SelectMany(w=>metrics.Select((m,i)=>
            new Observation("PAPER_DEMO","demo-executive",w,m,i,true,new('A',64)))).ToArray();
        var r=RacSyntheticExecutiveReportPdf.Build(Plan() with { Expected=metrics },rows);
        var text=Encoding.ASCII.GetString(r.Pdf!);
        Assert.True(r.PageCount>1);
        Assert.Contains($"Pagina {r.PageCount}/{r.PageCount}",text);
        Assert.Equal(r.PageCount,Regex.Matches(text,@"/Type /Page\b").Count);
        Assert.Contains("demo-metric-34",text);
    }

    [Fact]
    public void Incomplete_series_withholds_pdf_entirely()
    {
        var r=RacSyntheticExecutiveReportPdf.Build(Plan(),Rows()[..3]);
        Assert.Equal("EVIDENCE_INCOMPLETE",r.Status);
        Assert.Null(r.Pdf);
        Assert.Equal(0,r.PageCount);
        Assert.Contains("MISSING_METRIC:demo-count",r.Periods[1].Findings);
        Assert.False(r.ReportDelivered);
    }

    [Fact]
    public void Pdf_is_deterministic_static_and_has_no_external_actions()
    {
        var a=RacSyntheticExecutiveReportPdf.Build(Plan(),Rows());
        var b=RacSyntheticExecutiveReportPdf.Build(Plan() with {Expected=[Count,Cost]},Rows().Reverse().ToArray());
        Assert.Equal(a.Pdf,b.Pdf);
        Assert.Equal(RacSyntheticExecutiveReportSeries.Build(Plan(),Rows()).EvidenceSha256,a.EvidenceSha256);
        var text=Encoding.ASCII.GetString(a.Pdf!);
        Assert.DoesNotContain("/JavaScript",text);
        Assert.DoesNotContain("/OpenAction",text);
        Assert.DoesNotContain("/URI",text);
    }
}
