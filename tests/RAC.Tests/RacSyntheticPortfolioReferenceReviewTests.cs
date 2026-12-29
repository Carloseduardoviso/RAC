using RAC.Application;
using static RAC.Application.RacSyntheticPortfolioReferenceReview;
namespace RAC.Tests;
public sealed class RacSyntheticPortfolioReferenceReviewTests
{
    private static Reference[] References() =>
    [
        new(Metric.Capital, 1000m, 800m, 900m),
        new(Metric.Concentration, 40m, 60m, 50m),
        new(Metric.SectorShare, 20m, 30m, 15m),
        new(Metric.Loss, 10m, 7m, 7m),
        new(Metric.Risk, 4m, 5m, 4m),
        new(Metric.Reserve, 15m, 20m, 18m),
        new(Metric.Turnover, 90m, 110m, 80m)
    ];
    [Fact]
    public void Compares_all_declared_metrics_to_both_reference_sets()
    {
        var report = Evaluate("SYNTH_PORTFOLIO", References());
        Assert.Equal(7, report.Rows.Count);
        Assert.Equal(800m, Assert.Single(report.Rows, x => x.Metric == Metric.Capital).StricterReference);
        Assert.Equal(40m, Assert.Single(report.Rows, x => x.Metric == Metric.Concentration).StricterReference);
        Assert.Equal(20m, Assert.Single(report.Rows, x => x.Metric == Metric.Reserve).StricterReference);
        Assert.Equal(4m, Assert.Single(report.Rows, x => x.Metric == Metric.Risk).StricterReference);
        Assert.Equal(3, report.Rows.Count(x => x.Status == "OUTSIDE_DECLARED_REFERENCE"));
        Assert.False(report.TradingAuthorized);
        Assert.False(report.RiskChangeAuthorized);
    }
    [Fact]
    public void Missing_observation_remains_unknown()
    {
        var rows = References();
        rows[0] = rows[0] with { Observed = null };
        Assert.Equal("NOT_OBSERVED", Assert.Single(Evaluate("SYNTH_PORTFOLIO", rows).Rows, x => x.Metric == Metric.Capital).Status);
    }
    [Fact]
    public void Rejects_missing_or_repeated_metric()
    {
        var rows = References();
        Assert.Throws<ArgumentException>(() => Evaluate("SYNTH_PORTFOLIO", rows[..^1]));
        rows[^1] = rows[0];
        Assert.Throws<ArgumentException>(() => Evaluate("SYNTH_PORTFOLIO", rows));
    }
    [Fact]
    public void Rejects_invalid_reference_and_nonfictional_portfolio()
    {
        var rows = References();
        Assert.Throws<ArgumentException>(() => Evaluate("REAL_ACCOUNT", rows));
        rows[1] = rows[1] with { Global = -1m };
        Assert.Throws<ArgumentException>(() => Evaluate("SYNTH_PORTFOLIO", rows));
    }
}