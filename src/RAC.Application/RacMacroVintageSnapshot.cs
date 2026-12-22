using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Declared offline macroeconomic observations of closed reference periods.
/// No retrieval, official-source authentication, prediction or financial action.
/// </summary>
public static class RacMacroVintageSnapshot
{
    public sealed record Series(string Id, string Region, string Indicator, string Unit,
        string Frequency, string Adjustment, string SourceId);
    public sealed record Requirement(Series Series, DateOnly StartPeriod, int PeriodCount);
    public sealed record Vintage(Series Series, DateOnly PeriodStart, int Revision, decimal Value,
        DateTimeOffset PublishedUtc, DateTimeOffset AvailableUtc, string SourceSha256);
    public sealed record Snapshot(string Status, bool Complete, DateTimeOffset AsOfUtc,
        IReadOnlyList<Vintage> Values, IReadOnlyList<string> Findings, string EvidenceSha256)
    {
        public bool TradingAuthorized => false;
        public bool RecommendationProvided => false;
        public bool IndependentEvidenceAuthenticated => false;
        public bool AlertAuthorized => false;
        public bool RiskChangeAuthorized => false;
    }

    public static Snapshot Build(IReadOnlyList<Requirement> requirements, IReadOnlyList<Vintage> vintages,
        DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(requirements);
        ArgumentNullException.ThrowIfNull(vintages);
        if (asOf == default || requirements.Count is < 1 or > 32 || vintages.Count > 10000)
            throw new ArgumentException("Invalid macro vintage capacity.");
        asOf = asOf.ToUniversalTime();
        var requests = requirements.ToArray();
        if (requests.Any(r => r is null || !ValidSeries(r.Series) || r.PeriodCount is < 1 or > 120 ||
            !Aligned(r.StartPeriod, r.Series.Frequency)) ||
            requests.Select(r => r.Series.Id).Distinct(StringComparer.Ordinal).Count() != requests.Length ||
            requests.Sum(r => r.PeriodCount) > 1000)
            throw new ArgumentException("Invalid or ambiguous macro series requirement.");
        requests = requests.OrderBy(r => r.Series.Id, StringComparer.Ordinal).ToArray();

        // Explicit reference periods and their closing boundaries. This contract
        // excludes nowcasts and releases about periods which have not yet closed.
        var periods = new Dictionary<(string SeriesId, DateOnly Start), (Series Series, DateTimeOffset EndsUtc)>();
        try
        {
            foreach (var req in requests)
            {
                var months = req.Series.Frequency == "MONTHLY" ? 1 : 3;
                for (var i = 0; i < req.PeriodCount; i++)
                {
                    var start = req.StartPeriod.AddMonths(i * months);
                    var end = start.AddMonths(months);
                    periods.Add((req.Series.Id, start),
                        (req.Series, new DateTimeOffset(end.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)));
                }
            }
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new ArgumentException("Reference periods exceed supported calendar.", ex);
        }

        // Filter by availability BEFORE validating source metadata or including
        // its values in the digest; future revisions must not change history.
        var known = new List<Vintage>();
        foreach (var row in vintages)
        {
            ArgumentNullException.ThrowIfNull(row);
            if (row.AvailableUtc > asOf) continue;
            if (row.Series is null)
                throw new ArgumentException("Missing available series identity.");
            if (!periods.TryGetValue((row.Series.Id, row.PeriodStart), out var expected)) continue;
            if (!ValidSeries(row.Series) || row.Revision is < 1 or > 10000 ||
                row.Value is < -1_000_000_000_000_000m or > 1_000_000_000_000_000m ||
                row.PublishedUtc < expected.EndsUtc || row.AvailableUtc < row.PublishedUtc ||
                !ValidDigest(row.SourceSha256))
                throw new ArgumentException("Invalid available macro vintage.");

            known.Add(row with
            {
                PublishedUtc = row.PublishedUtc.ToUniversalTime(),
                AvailableUtc = row.AvailableUtc.ToUniversalTime()
            });
        }

        var canonical = known.Distinct().OrderBy(r => r.Series.Id, StringComparer.Ordinal)
            .ThenBy(r => r.PeriodStart).ThenBy(r => r.Revision)
            .ThenBy(r => r.Series.Region, StringComparer.Ordinal).ThenBy(r => r.Series.Indicator, StringComparer.Ordinal)
            .ThenBy(r => r.Series.Unit, StringComparer.Ordinal).ThenBy(r => r.Series.Frequency, StringComparer.Ordinal)
            .ThenBy(r => r.Series.Adjustment, StringComparer.Ordinal).ThenBy(r => r.Series.SourceId, StringComparer.Ordinal)
            .ThenBy(r => r.PublishedUtc).ThenBy(r => r.AvailableUtc)
            .ThenBy(r => r.Value).ThenBy(r => r.SourceSha256, StringComparer.Ordinal).ToArray();

        var byPeriod = canonical.ToLookup(r => (r.Series.Id, r.PeriodStart));
        var findings = new SortedSet<string>(StringComparer.Ordinal);
        var selected = new List<Vintage>();
        foreach (var item in periods.OrderBy(k => k.Key.SeriesId, StringComparer.Ordinal).ThenBy(k => k.Key.Start))
        {
            var key = item.Key.SeriesId + ":" + item.Key.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var rows = byPeriod[item.Key].ToArray();
            if (rows.Length == 0)
            {
                findings.Add("MISSING_PERIOD:" + key);
                continue;
            }
            if (rows.Any(r => r.Series != item.Value.Series))
            {
                findings.Add("SERIES_METADATA_MISMATCH:" + key);
                continue;
            }
            if (rows.GroupBy(r => r.Revision).Any(g => g.Count() != 1))
            {
                findings.Add("CONFLICTING_REVISION:" + key);
                continue;
            }
            if (rows.Where((r, index) => r.Revision != index + 1).Any())
            {
                findings.Add("REVISION_GAP:" + key);
                continue;
            }
            if (rows.Skip(1).Where((r, index) => r.PublishedUtc <= rows[index].PublishedUtc ||
                r.AvailableUtc <= rows[index].AvailableUtc).Any())
            {
                findings.Add("NON_MONOTONIC_REVISION:" + key);
                continue;
            }
            selected.Add(rows[^1]);
        }

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_MACRO_VINTAGE_DECLARATION_V1", AsOfUtc = asOf, Requirements = requests,
            Known = canonical.Select(r => new
            {
                r.Series, r.PeriodStart, r.Revision, Value = r.Value.ToString("G29", CultureInfo.InvariantCulture),
                r.PublishedUtc, r.AvailableUtc, r.SourceSha256
            }),
            Findings = findings.ToArray()
        })));
        var complete = findings.Count == 0;
        return new(complete ? "DECLARED_POINT_IN_TIME_ONLY" : "EVIDENCE_INCOMPLETE", complete, asOf,
            Array.AsReadOnly(complete ? selected.ToArray() : Array.Empty<Vintage>()),
            Array.AsReadOnly(findings.ToArray()), digest);
    }

    private static bool ValidSeries(Series? s) => s is not null &&
        RacTreasuryPlanning.ValidId(s.Id) && RacTreasuryPlanning.ValidId(s.Region) &&
        RacTreasuryPlanning.ValidId(s.SourceId) &&
        s.Indicator is "INTEREST_RATE" or "INFLATION" or "EMPLOYMENT" or "ACTIVITY" or "LIQUIDITY" &&
        s.Unit is "PERCENT" or "INDEX" or "COUNT" or "RATIO" or "BASIS_POINTS" &&
        s.Frequency is "MONTHLY" or "QUARTERLY" && s.Adjustment is "SA" or "NSA" or "NA";

    private static bool Aligned(DateOnly period, string frequency) => period != default &&
        period.Day == 1 && (frequency == "MONTHLY" || (period.Month - 1) % 3 == 0);

    private static bool ValidDigest(string? digest) => digest is { Length: 64 } &&
        digest.All(c => c is >= 'A' and <= 'F' or >= '0' and <= '9');
}
