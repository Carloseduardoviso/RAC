namespace RAC.Application;

/// <summary>Supplementary accounting arithmetic for declared fictional examples only.
/// Inputs are synthetic BRL totals on a common declared basis, not licensed market
/// quotations or verified filings. No strategy, ranking, valuation opinion or execution.</summary>
public static class RacEquityIndicatorIllustration
{
    private const decimal MaximumAmount = 1_000_000_000_000_000m;
    private const decimal MinimumDenominator = .01m;

    public sealed record Example(string ExampleId, decimal? MarketCapitalization, decimal? NetIncome,
        decimal? BookEquity, decimal? Nopat, decimal? StartInvestedCapital,
        decimal? EndInvestedCapital, decimal? GrossDebt, decimal? OperatingCashFlow);

    public sealed record Report(string ExampleId, decimal? PriceEarnings, decimal? PriceBook,
        decimal? ReturnOnInvestedCapital, decimal? GrossDebt, decimal? OperatingCashFlow)
    {
        public bool TradingAuthorized => false;
        public bool RankingAuthorized => false;
        public bool SourceVerified => false;
    }

    public static Report Calculate(Example example)
    {
        ArgumentNullException.ThrowIfNull(example);
        var id = example.ExampleId;
        if (id is null || !id.StartsWith("SYNTH_", StringComparison.Ordinal) ||
            id.Length is < 7 or > 38 || id[6..].Any(c => !(c is >= 'A' and <= 'Z' or >= '0' and <= '9')))
            throw new ArgumentException("Only declared fictional example IDs are accepted.", nameof(example));

        decimal?[] amounts = [example.MarketCapitalization, example.NetIncome, example.BookEquity,
            example.Nopat, example.StartInvestedCapital, example.EndInvestedCapital, example.GrossDebt,
            example.OperatingCashFlow];
        if (amounts.Any(x => x is < -MaximumAmount or > MaximumAmount) ||
            example.MarketCapitalization is < 0m || example.GrossDebt is < 0m)
            throw new ArgumentException("Invalid declared example amounts.", nameof(example));

        var market = example.MarketCapitalization is > 0m ? example.MarketCapitalization : null;
        decimal? averageCapital =
            example.StartInvestedCapital is >= MinimumDenominator &&
            example.EndInvestedCapital is >= MinimumDenominator
            ? (example.StartInvestedCapital + example.EndInvestedCapital) / 2m : null;

        return new(id, Ratio(market, example.NetIncome), Ratio(market, example.BookEquity),
            Ratio(example.Nopat, averageCapital), example.GrossDebt, example.OperatingCashFlow);
    }

    private static decimal? Ratio(decimal? numerator, decimal? denominator) =>
        numerator.HasValue && denominator is >= MinimumDenominator ? numerator.Value / denominator.Value : null;
}
