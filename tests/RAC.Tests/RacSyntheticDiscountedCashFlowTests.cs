using RAC.Application;
using static RAC.Application.RacSyntheticDiscountedCashFlow;
namespace RAC.Tests;
public sealed class RacSyntheticDiscountedCashFlowTests
{
    [Fact]
    public void Illustrates_declared_cash_flows_and_discount_rate_sensitivity()
    {
        var report = Evaluate("SYNTH_ABC", [110m, 121m], [.10m, .20m, 0m]);
        Assert.Equal(3, report.Scenarios.Count);
        Assert.Equal(200m, Assert.Single(report.Scenarios, x => x.DiscountRate == .10m).PresentValue);
        Assert.Equal(231m, report.MaximumIllustrativeValue);
        Assert.Equal(Assert.Single(report.Scenarios, x => x.DiscountRate == .20m).PresentValue, report.MinimumIllustrativeValue);
        Assert.False(report.RealPriceEstimated);
        Assert.False(report.TradingAuthorized);
    }

    [Fact]
    public void Single_terminal_payment_is_discounted_at_its_declared_period()
    {
        var report = Evaluate("SYNTH_BOND", [0m, 144m], [.20m]);
        Assert.Equal(100m, Assert.Single(report.Scenarios).PresentValue);
    }

    [Fact]
    public void No_future_flows_gives_zero_not_a_guarantee()
    {
        var report = Evaluate("SYNTH_ZERO", [0m, 0m], [0m, .30m]);
        Assert.Equal(0m, report.MaximumIllustrativeValue);
        Assert.False(report.TradingAuthorized);
    }

    [Fact]
    public void Invalid_inputs_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => Evaluate("ACTUAL", [100m], [.10m]));
        Assert.Throws<ArgumentException>(() => Evaluate("SYNTH_A", [], [.10m]));
        Assert.Throws<ArgumentException>(() => Evaluate("SYNTH_A", [-1m], [.10m]));
        Assert.Throws<ArgumentException>(() => Evaluate("SYNTH_A", [100m], [-.10m]));
        Assert.Throws<ArgumentException>(() => Evaluate("SYNTH_A", [100m], [.10m, .10m]));
        Assert.Throws<ArgumentException>(() => Evaluate("SYNTH_A", [100m], [2m]));
    }

    [Fact]
    public void Scenario_order_is_deterministic()
    {
        var a = Evaluate("SYNTH_A", [100m, 100m], [.20m, .10m, 0m]);
        var b = Evaluate("SYNTH_A", [100m, 100m], [0m, .10m, .20m]);
        Assert.Equal(a.Scenarios, b.Scenarios);
    }
}