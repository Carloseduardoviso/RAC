using RAC.Application;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacExecutiveReportPeriods;

namespace RAC.Tests;

public sealed class RacSyntheticExecutiveReportSeriesTests
{
    private static readonly MetricKey Cost = new(Category.Costs, "demo-cost", "BRL");
    private static readonly MetricKey Tasks = new(Category.Operations, "demo-tasks", "COUNT");
    private static readonly DateOnly Cutoff = new(2028, 3, 20);
    private static readonly Window January = new(new(2028, 1, 1), new(2028, 2, 1));
    private static readonly Window February = new(new(2028, 2, 1), new(2028, 3, 1));
    private static RacSyntheticExecutiveReportSeries.Request Plan() =>
        new("SYNTHETIC_ONLY", "PAPER_DEMO", "demo-wallet", Cadence.Monthly, Cutoff, 2, [Cost, Tasks]);
    private static Observation[] Rows() =>
    [
        new("PAPER_DEMO", "demo-wallet", January, Cost, 1.25m, true, new('A', 64)),
        new("PAPER_DEMO", "demo-wallet", January, Tasks, 3m, true, new('B', 64)),
        new("PAPER_DEMO", "demo-wallet", February, Cost, 2.5m, true, new('C', 64)),
        new("PAPER_DEMO", "demo-wallet", February, Tasks, 0m, true, new('D', 64))
    ];

    [Fact]
    public void Calendar_and_csv_combine_closed_periods_with_one_header_and_explicit_scope()
    {
        var r = RacSyntheticExecutiveReportSeries.Build(Plan(), Rows());
        Assert.Equal("DECLARED_SERIES_ONLY", r.Status);
        Assert.Equal(new[] { January, February }, r.Periods.Select(x => x.Period).ToArray());
        var lines = r.Csv!.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, lines.Length);
        Assert.StartsWith("environment,portfolio,", lines[0]);
        Assert.Contains("2028-01-01,2028-02-01,Costs,demo-cost,BRL,1.25,", lines[1]);
        Assert.Contains("2028-02-01,2028-03-01,Operations,demo-tasks,COUNT,0,", lines[4]);
        Assert.False(r.RealDataVerified);
        Assert.False(r.ReportDelivered);
        Assert.False(r.TradingAuthorized);
        Assert.False(r.ScheduleCreated);
    }

    [Fact]
    public void Missing_or_unknown_period_metric_withholds_all_csv_rows()
    {
        var rows = Rows();
        var missing = RacSyntheticExecutiveReportSeries.Build(Plan(), rows[..3]);
        Assert.Equal("EVIDENCE_INCOMPLETE", missing.Status);
        Assert.Null(missing.Csv);
        Assert.Equal("DECLARED_REPORT_ONLY", missing.Periods[0].Status);
        Assert.Contains("MISSING_METRIC:demo-tasks", missing.Periods[1].Findings);
        var unknown = RacSyntheticExecutiveReportSeries.Build(Plan(), [..rows[..3], rows[3] with { Value = null }]);
        Assert.Null(unknown.Csv);
        Assert.Contains("UNKNOWN_METRIC:demo-tasks", unknown.Periods[1].Findings);
    }

    [Fact]
    public void Conflict_in_one_period_does_not_export_another_period()
    {
        var rows = Rows();
        var r = RacSyntheticExecutiveReportSeries.Build(Plan(), [..rows, rows[2] with { Value = 999m }]);
        Assert.Null(r.Csv);
        Assert.Contains("CONFLICTING_METRIC:demo-cost", r.Periods[1].Findings);
        Assert.False(r.ReportDelivered);
    }

    [Fact]
    public void Observations_must_belong_to_calendar_portfolio_and_environment()
    {
        var rows = Rows();
        Assert.Throws<ArgumentException>(() => RacSyntheticExecutiveReportSeries.Build(Plan(), [..rows, rows[0] with { Period = new(new(2028, 3, 1), new(2028, 4, 1)) }]));
        Assert.Throws<ArgumentException>(() => RacSyntheticExecutiveReportSeries.Build(Plan(), [..rows, rows[0] with { Portfolio = "demo-other" }]));
        Assert.Throws<ArgumentException>(() => RacSyntheticExecutiveReportSeries.Build(Plan(), [..rows, rows[0] with { Environment = "TRAINING_DEMO" }]));
    }

    [Fact]
    public void Series_identity_and_csv_are_deterministic_for_equivalent_orderings()
    {
        var rows = Rows();
        var a = RacSyntheticExecutiveReportSeries.Build(Plan(), rows);
        var b = RacSyntheticExecutiveReportSeries.Build(Plan() with { Expected = [Tasks, Cost] }, rows.Reverse().ToArray());
        Assert.Equal(a.Csv, b.Csv);
        Assert.Equal(a.EvidenceSha256, b.EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256, RacSyntheticExecutiveReportSeries.Build(Plan(), [rows[0] with { Value = 1.26m }, ..rows[1..]]).EvidenceSha256);
    }
}
