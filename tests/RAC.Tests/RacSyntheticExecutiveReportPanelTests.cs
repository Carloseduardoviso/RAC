using RAC.Application;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacExecutiveReportPeriods;

namespace RAC.Tests;

public sealed class RacSyntheticExecutiveReportPanelTests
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
    public void Panel_renders_both_closed_windows_from_actual_series()
    {
        var panel = RacSyntheticExecutiveReportPanel.Build(Plan(), Rows());
        Assert.Contains("Dados ficticios", panel.Html);
        Assert.Contains("2028-01-01", panel.Html);
        Assert.Contains("2028-03-01", panel.Html);
        Assert.Contains("123.45", panel.Html);
        Assert.Contains("98.76", panel.Html);
        Assert.Contains("demo-count", panel.Html);
        Assert.False(panel.RealDataVerified);
        Assert.False(panel.TradingAuthorized);
    }

    [Fact]
    public void Csv_download_matches_composed_export_byte_for_byte()
    {
        var panel = RacSyntheticExecutiveReportPanel.Build(Plan(), Rows());
        var source = RacSyntheticExecutiveReportSeries.Build(Plan(), Rows());
        Assert.Equal(source.Csv, panel.Csv);
        Assert.Equal(source.EvidenceSha256, panel.EvidenceSha256);
        Assert.Contains("href=\"executive-series-demo.csv\" download", panel.Html);
    }

    [Fact]
    public void Incomplete_period_withholds_entire_metrics_table_and_csv_link()
    {
        var panel = RacSyntheticExecutiveReportPanel.Build(Plan(), Rows()[..3]);
        Assert.Null(panel.Csv);
        Assert.Contains("MISSING_METRIC:demo-count", panel.Html);
        Assert.DoesNotContain("123.45", panel.Html);
        Assert.DoesNotContain("98.76", panel.Html);
        Assert.DoesNotContain("href=\"executive-series-demo.csv\"", panel.Html);
    }

    [Fact]
    public void Html_is_accessible_static_and_has_no_remote_dependency()
    {
        var panel = RacSyntheticExecutiveReportPanel.Build(Plan(), Rows());
        Assert.Contains("<html lang=\"pt-BR\">", panel.Html);
        Assert.Contains("name=\"viewport\"", panel.Html);
        Assert.Contains("<caption>", panel.Html);
        Assert.Contains("scope=\"col\"", panel.Html);
        Assert.DoesNotContain("<script", panel.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https:", panel.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<form", panel.Html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Output_is_deterministic_for_equivalent_inputs()
    {
        var a = RacSyntheticExecutiveReportPanel.Build(Plan(), Rows());
        var b = RacSyntheticExecutiveReportPanel.Build(Plan() with { Expected = [Count, Cost] }, Rows().Reverse().ToArray());
        Assert.Equal(a.Html, b.Html);
        Assert.Equal(a.Csv, b.Csv);
    }
}
