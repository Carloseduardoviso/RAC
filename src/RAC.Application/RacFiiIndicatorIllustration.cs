namespace RAC.Application;

/// <summary>
/// Arithmetic for declared fictional real-estate fund examples only.
/// Monetary totals use a common BRL basis; area is in the same declared unit.
/// This does not authenticate sources, assess investment quality or recommend trades.
/// </summary>
public static class RacFiiIndicatorIllustration
{
    private const decimal MaximumAmount = 1_000_000_000_000_000m;
    private const decimal MinimumDenominator = .01m;

    public sealed record Example(string ExampleId, decimal? MarketCapitalization, decimal? BookEquity,
        decimal? Distributions12Months, decimal? TotalArea, decimal? VacantArea, decimal? GrossDebt,
        decimal? TotalAssets, decimal? ContractedRent, decimal? CollectedRent,
        decimal? AverageDailyTurnover, decimal? RecurringDistributableResult12Months);

    public sealed record Report(string ExampleId, decimal? DistributionYield, decimal? PriceBook,
        decimal? PhysicalVacancy, decimal? DebtToAssets, decimal? RentCollectionRatio,
        decimal? AverageDailyTurnover, decimal? DistributionCoverage)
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

        decimal?[] nonnegative = [example.MarketCapitalization, example.Distributions12Months,
            example.TotalArea, example.VacantArea, example.GrossDebt, example.TotalAssets,
            example.ContractedRent, example.CollectedRent, example.AverageDailyTurnover];
        if (nonnegative.Any(x => x is < 0m or > MaximumAmount) ||
            example.BookEquity is < -MaximumAmount or > MaximumAmount ||
            example.RecurringDistributableResult12Months is < -MaximumAmount or > MaximumAmount ||
            (example.TotalArea.HasValue && example.VacantArea.HasValue && example.VacantArea > example.TotalArea))
            throw new ArgumentException("Invalid declared example amounts or area.", nameof(example));

        var market = example.MarketCapitalization is > 0m ? example.MarketCapitalization : null;
        return new(id, Ratio(example.Distributions12Months, market), Ratio(market, example.BookEquity),
            Ratio(example.VacantArea, example.TotalArea), Ratio(example.GrossDebt, example.TotalAssets),
            Ratio(example.CollectedRent, example.ContractedRent), example.AverageDailyTurnover,
            Ratio(example.RecurringDistributableResult12Months, example.Distributions12Months));
    }

    private static decimal? Ratio(decimal? numerator, decimal? denominator) =>
        numerator.HasValue && denominator is >= MinimumDenominator ? numerator.Value / denominator.Value : null;
}
