using RAC.Application;
using static RAC.Application.RacEquityIndicatorIllustration;

namespace RAC.Tests;

public sealed class RacEquityIndicatorIllustrationTests
{
    private static Example Fixture => new("SYNTH_A", 1200m, 120m, 600m, 90m, 400m, 500m, 100m, 80m);

    [Fact]
    public void Declared_examples_calculate_ratios_without_recommendation()
    {
        var r = Calculate(Fixture);
        Assert.Equal(10m, r.PriceEarnings);
        Assert.Equal(2m, r.PriceBook);
        Assert.Equal(.2m, r.ReturnOnInvestedCapital);
        Assert.Equal(100m, r.GrossDebt);
        Assert.Equal(80m, r.OperatingCashFlow);
        Assert.False(r.TradingAuthorized);
        Assert.False(r.RankingAuthorized);
    }

    [Fact]
    public void Loss_does_not_produce_price_earnings_and_negative_nopat_is_preserved()
    {
        var r = Calculate(Fixture with { NetIncome = -120m, Nopat = -90m, OperatingCashFlow = -50m });
        Assert.Null(r.PriceEarnings);
        Assert.Equal(2m, r.PriceBook);
        Assert.Equal(-.2m, r.ReturnOnInvestedCapital);
        Assert.Equal(-50m, r.OperatingCashFlow);
    }

    [Fact]
    public void Missing_fields_are_not_imputed_and_zero_debt_is_observed()
    {
        var r = Calculate(Fixture with { MarketCapitalization = null, GrossDebt = 0m, OperatingCashFlow = null, EndInvestedCapital = null });
        Assert.Null(r.PriceEarnings);
        Assert.Null(r.PriceBook);
        Assert.Null(r.ReturnOnInvestedCapital);
        Assert.Equal(0m, r.GrossDebt);
        Assert.Null(r.OperatingCashFlow);
    }

    [Fact]
    public void Nonpositive_and_subcent_denominators_abstain()
    {
        var r = Calculate(Fixture with { NetIncome = .001m, BookEquity = -10m, StartInvestedCapital = 0m });
        Assert.Null(r.PriceEarnings);
        Assert.Null(r.PriceBook);
        Assert.Null(r.ReturnOnInvestedCapital);
        var noCapitalization = Calculate(Fixture with { MarketCapitalization = 0m });
        Assert.Null(noCapitalization.PriceEarnings);
        Assert.Null(noCapitalization.PriceBook);
    }

    [Fact]
    public void Input_is_bounded_and_fictional_only()
    {
        Assert.Throws<ArgumentException>(() => Calculate(Fixture with { ExampleId = "ACTUAL3" }));
        Assert.Throws<ArgumentException>(() => Calculate(Fixture with { GrossDebt = -1m }));
        Assert.Throws<ArgumentException>(() => Calculate(Fixture with { MarketCapitalization = -1m }));
        Assert.Throws<ArgumentException>(() => Calculate(Fixture with { NetIncome = decimal.MaxValue }));
    }
}
