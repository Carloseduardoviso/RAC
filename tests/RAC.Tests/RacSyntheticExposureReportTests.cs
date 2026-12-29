using RAC.Application;
using static RAC.Application.RacSyntheticExposureReport;
namespace RAC.Tests;

public sealed class RacSyntheticExposureReportTests
{
    private static readonly DateTimeOffset Day = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static Position[] Positions() =>
    [
        new("SYNTH_A", "SYNTH_1", "EQUITY", 300m),
        new("SYNTH_A", "SYNTH_2", "FII", 100m),
        new("SYNTH_B", "SYNTH_3", "EQUITY", 200m),
        new("SYNTH_B", "SYNTH_4", "CASH", 400m)
    ];
    private static EquityPoint[] Timeline() =>
        [new(Day, 1000m), new(Day.AddDays(1), 1250m), new(Day.AddDays(2), 1000m)];

    [Fact]
    public void Reports_declared_exposure_by_account_and_class_without_authority()
    {
        var result = Evaluate(Positions(), Timeline());
        Assert.Equal(1000m, result.Total);
        Assert.Equal(50m, Assert.Single(result.ByClass, x => x.Key == "EQUITY").SharePercent);
        Assert.Equal(40m, Assert.Single(result.ByAccount, x => x.Key == "SYNTH_A").SharePercent);
        Assert.Equal(75m, Assert.Single(result.ByAccountAndClass, x => x.Account == "SYNTH_A" && x.AssetClass == "EQUITY").AccountSharePercent);
        Assert.Equal(20m, result.MaximumDrawdownPercent);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.RiskChangeAuthorized);
    }

    [Fact]
    public void Empty_timeline_does_not_invent_drawdown()
        => Assert.Null(Evaluate(Positions(), []).MaximumDrawdownPercent);

    [Fact]
    public void Duplicate_position_rows_are_not_counted_twice()
        => Assert.Throws<ArgumentException>(() => Evaluate([.. Positions(), Positions()[0]], Timeline()));

    [Fact]
    public void Rejects_nonfictional_account_and_negative_values()
    {
        var positions = Positions();
        positions[0] = positions[0] with { Account = "ACTUAL" };
        Assert.Throws<ArgumentException>(() => Evaluate(positions, Timeline()));
        positions = Positions();
        positions[0] = positions[0] with { Value = -1m };
        Assert.Throws<ArgumentException>(() => Evaluate(positions, Timeline()));
    }

    [Fact]
    public void Timeline_requires_chronology_and_matching_final_total()
    {
        Assert.Throws<ArgumentException>(() => Evaluate(Positions(), Timeline().Reverse().ToArray()));
        Assert.Throws<ArgumentException>(() => Evaluate(Positions(), [new(Day, 999m)]));
    }

    [Fact]
    public void Zero_total_does_not_invent_shares()
    {
        var result = Evaluate([new("SYNTH_A", "SYNTH_1", "CASH", 0m)], []);
        Assert.Null(Assert.Single(result.ByClass).SharePercent);
        Assert.Null(Assert.Single(result.ByAccountAndClass).AccountSharePercent);
    }
}