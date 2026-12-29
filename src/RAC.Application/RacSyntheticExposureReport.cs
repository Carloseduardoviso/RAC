namespace RAC.Application;

/// <summary>Arithmetic on declared fictional, single-unit valuations; no policy, trading advice or authority.</summary>
public static class RacSyntheticExposureReport
{
    public sealed record Position(string Account, string Id, string AssetClass, decimal Value);
    public sealed record EquityPoint(DateTimeOffset At, decimal Value);
    public sealed record Share(string Key, decimal Amount, decimal? SharePercent);
    public sealed record AccountClassShare(string Account, string AssetClass, decimal Amount, decimal? AccountSharePercent);
    public sealed record Report(decimal Total, IReadOnlyList<Share> ByAccount, IReadOnlyList<Share> ByClass,
        IReadOnlyList<AccountClassShare> ByAccountAndClass, decimal? MaximumDrawdownPercent)
    {
        public bool TradingAuthorized => false;
        public bool RiskChangeAuthorized => false;
    }

    public static Report Evaluate(IReadOnlyList<Position> positions, IReadOnlyList<EquityPoint> timeline)
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(timeline);
        if (positions.Count is < 1 or > 1000 || timeline.Count > 1000)
            throw new ArgumentException("Invalid fictional report size.");
        var rows = positions.ToArray();
        var points = timeline.ToArray();
        if (rows.Length is < 1 or > 1000 || points.Length > 1000 ||
            rows.Any(x => x is null || !Synthetic(x.Account) || !Synthetic(x.Id) ||
                x.AssetClass is not ("EQUITY" or "FII" or "CASH" or "BOND" or "CRYPTO" or "FUND") || !ValidValue(x.Value)) ||
            rows.Select(x => (x.Account, x.Id)).Distinct().Count() != rows.Length)
            throw new ArgumentException("Invalid or repeated fictional position.");
        var total = rows.Sum(x => x.Value);
        decimal? drawdown = null;
        if (points.Length > 0)
        {
            if (points.Any(x => x is null || x.At == default || !ValidValue(x.Value)) ||
                points[^1].Value != total)
                throw new ArgumentException("Invalid fictional valuation history.");
            decimal peak = 0m;
            for (int i = 0; i < points.Length; i++)
            {
                var p = points[i];
                if (i > 0 && p.At <= points[i - 1].At)
                    throw new ArgumentException("Valuation history must be chronological.");
                peak = Math.Max(peak, p.Value);
                if (peak > 0m)
                {
                    var loss = (peak - p.Value) / peak * 100m;
                    drawdown = Math.Max(drawdown ?? 0m, loss);
                }
            }
        }
        var accounts = rows.GroupBy(x => x.Account).OrderBy(g => g.Key, StringComparer.Ordinal).ToArray();
        var accountShares = accounts.Select(g => new Share(g.Key, g.Sum(x => x.Value), Percent(g.Sum(x => x.Value), total))).ToArray();
        var classShares = rows.GroupBy(x => x.AssetClass).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new Share(g.Key, g.Sum(x => x.Value), Percent(g.Sum(x => x.Value), total))).ToArray();
        var breakdown = accounts.SelectMany(g => g.GroupBy(x => x.AssetClass).OrderBy(c => c.Key, StringComparer.Ordinal)
            .Select(c => new AccountClassShare(g.Key, c.Key, c.Sum(x => x.Value), Percent(c.Sum(x => x.Value), g.Sum(x => x.Value))))).ToArray();
        return new(total, Array.AsReadOnly(accountShares), Array.AsReadOnly(classShares), Array.AsReadOnly(breakdown), drawdown);
    }

    private static decimal? Percent(decimal value, decimal total) => total > 0m ? value / total * 100m : null;
    private static bool ValidValue(decimal value) => value is >= 0m and <= 1_000_000_000_000m;
    private static bool Synthetic(string? value) => value is { Length: > 6 and <= 64 } &&
        value.StartsWith("SYNTH_", StringComparison.Ordinal) && value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
}