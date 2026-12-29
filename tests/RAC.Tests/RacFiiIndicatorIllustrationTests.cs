using static RAC.Application.RacFiiIndicatorIllustration;
namespace RAC.Tests;

public sealed class RacFiiIndicatorIllustrationTests
{
    private static Example Fixture => new("SYNTH_FII1", 1000m, 800m, 120m, 1000m, 150m, 200m, 1200m, 150m, 135m, 25m, 132m);

    [Fact]
    public void Computes_declared_ratios_and_preserves_turnover_without_advice()
    {
        var r = Calculate(Fixture);
        Assert.Equal(.12m, r.DistributionYield);
        Assert.Equal(1.25m, r.PriceBook);
        Assert.Equal(.15m, r.PhysicalVacancy);
        Assert.Equal(200m / 1200m, r.DebtToAssets);
        Assert.Equal(.9m, r.RentCollectionRatio);
        Assert.Equal(25m, r.AverageDailyTurnover);
        Assert.Equal(1.1m, r.DistributionCoverage);
        Assert.False(r.TradingAuthorized);
        Assert.False(r.RankingAuthorized);
        Assert.False(r.SourceVerified);
    }

    [Fact]
    public void Missing_inputs_remain_null_and_observed_zero_is_not_missing()
    {
        var r = Calculate(Fixture with { Distributions12Months = null, VacantArea = 0m,
            BookEquity = null, GrossDebt = 0m, AverageDailyTurnover = 0m, CollectedRent = null });
        Assert.Null(r.DistributionYield);
        Assert.Null(r.PriceBook);
        Assert.Equal(0m, r.PhysicalVacancy);
        Assert.Equal(0m, r.DebtToAssets);
        Assert.Null(r.RentCollectionRatio);
        Assert.Equal(0m, r.AverageDailyTurnover);
        Assert.Null(r.DistributionCoverage);
    }

    [Fact]
    public void Nonpositive_and_subcent_denominators_do_not_fabricate_ratios()
    {
        var r = Calculate(Fixture with { MarketCapitalization = 0m, BookEquity = -1m,
            TotalArea = 0m, VacantArea = 0m, TotalAssets = .001m,
            ContractedRent = 0m, CollectedRent = 0m, Distributions12Months = 0m });
        Assert.Null(r.DistributionYield);
        Assert.Null(r.PriceBook);
        Assert.Null(r.PhysicalVacancy);
        Assert.Null(r.DebtToAssets);
        Assert.Null(r.RentCollectionRatio);
        Assert.Null(r.DistributionCoverage);
    }

    [Fact]
    public void Negative_recurring_result_is_visible_without_a_sustainability_claim()
    {
        var r = Calculate(Fixture with { RecurringDistributableResult12Months = -60m });
        Assert.Equal(-.5m, r.DistributionCoverage);
        Assert.False(r.SourceVerified);
    }

    [Fact]
    public void Invalid_inputs_and_nonfictional_ids_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => Calculate(Fixture with { ExampleId = "REAL11" }));
        Assert.Throws<ArgumentException>(() => Calculate(Fixture with { VacantArea = 1001m }));
        Assert.Throws<ArgumentException>(() => Calculate(Fixture with { Distributions12Months = -1m }));
        Assert.Throws<ArgumentException>(() => Calculate(Fixture with { AverageDailyTurnover = -1m }));
        Assert.Throws<ArgumentException>(() => Calculate(Fixture with { GrossDebt = decimal.MaxValue }));
        Assert.Throws<ArgumentException>(() => Calculate(Fixture with { MarketCapitalization = -1m }));
        Assert.Throws<ArgumentException>(() => Calculate(Fixture with { ContractedRent = -1m }));
    }

    [Fact]
    public void Report_does_not_cap_declared_collection_or_leverage_ratios()
    {
        var r = Calculate(Fixture with { CollectedRent = 160m, GrossDebt = 1500m });
        Assert.Equal(160m / 150m, r.RentCollectionRatio);
        Assert.Equal(1.25m, r.DebtToAssets);
    }
}
