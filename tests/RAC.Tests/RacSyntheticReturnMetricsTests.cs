using RAC.Application;
namespace RAC.Tests;

public sealed class RacSyntheticReturnMetricsTests
{
    private static readonly DateOnly Start = new(2027,1,1);
    private static RacSyntheticReturnMetrics.Observation[] Example() =>
        [new(Start,.11m,.05m), new(Start.AddDays(1),-.09m,-.05m),new(Start.AddDays(2),.11m,.05m)];

    [Fact]
    public void Known_paired_fixture_reports_net_return_drawdown_and_risk_metrics()
    {
        var r=RacSyntheticReturnMetrics.Calculate("SYNTHETIC_ONLY",0m,Example());
        Assert.Equal(.121211,r.NetReturn,10);
        Assert.Equal(.047375,r.BenchmarkNetReturn,10);
        Assert.Equal(.09,r.MaxDrawdown,10);
        Assert.Equal(.375277674973257,r.Sharpe!.Value,10);
        Assert.Equal(.833950388829459,r.Sortino!.Value,10);
        Assert.Equal(.01,r.JensenAlpha!.Value,10);
        Assert.Equal(2,r.Beta!.Value,10);
        Assert.False(r.TradingAuthorized);
        Assert.False(r.RecommendationProvided);
    }

    [Fact]
    public void Constant_benchmark_and_no_downside_are_not_reported_as_zero_ratios()
    {
        var r=RacSyntheticReturnMetrics.Calculate("SYNTHETIC_ONLY",.01m,
            [new(Start,.02m,.01m),new(Start.AddDays(1),.02m,.01m)]);
        Assert.Null(r.Sharpe);
        Assert.Null(r.Sortino);
        Assert.Null(r.JensenAlpha);
        Assert.Null(r.Beta);
        Assert.Equal(0,r.MaxDrawdown);
    }

    [Fact]
    public void Risk_free_reference_reduces_expected_excess_and_downside_is_measured_against_it()
    {
        var r=RacSyntheticReturnMetrics.Calculate("SYNTHETIC_ONLY",.02m,
            [new(Start,.01m,0m),new(Start.AddDays(1),.03m,.02m)]);
        Assert.Equal(0,r.Sharpe!.Value,10);
        Assert.Equal(0,r.Sortino!.Value,10);
        Assert.Equal(.01,r.JensenAlpha!.Value,10);
    }

    [Fact]
    public void Invalid_modes_dates_or_returns_are_rejected()
    {
        var rows=Example();
        Assert.Throws<ArgumentException>(()=>RacSyntheticReturnMetrics.Calculate("LIVE",0m,rows));
        Assert.Throws<ArgumentException>(()=>RacSyntheticReturnMetrics.Calculate("SYNTHETIC_ONLY",0m,[rows[0]]));
        Assert.Throws<ArgumentException>(()=>RacSyntheticReturnMetrics.Calculate("SYNTHETIC_ONLY",0m,[rows[0],rows[2]]));
        Assert.Throws<ArgumentException>(()=>RacSyntheticReturnMetrics.Calculate("SYNTHETIC_ONLY",0m,[rows[0],rows[0]]));
        Assert.Throws<ArgumentException>(()=>RacSyntheticReturnMetrics.Calculate("SYNTHETIC_ONLY",0m,[rows[0],rows[1] with{NetReturn=-1.01m}]));
    }

    [Fact]
    public void Total_loss_remains_total_loss_after_a_later_positive_period()
    {
        var r=RacSyntheticReturnMetrics.Calculate("SYNTHETIC_ONLY",0m,
            [new(Start,-1m,0m),new(Start.AddDays(1),.5m,.02m)]);
        Assert.Equal(-1,r.NetReturn,10);
        Assert.Equal(1,r.MaxDrawdown,10);
    }

    [Fact]
    public void Input_order_does_not_change_a_paired_daily_report()
    {
        var rows=Example();
        Assert.Equal(RacSyntheticReturnMetrics.Calculate("SYNTHETIC_ONLY",0m,rows),
            RacSyntheticReturnMetrics.Calculate("SYNTHETIC_ONLY",0m,rows.Reverse().ToArray()));
    }
}
