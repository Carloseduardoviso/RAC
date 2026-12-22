using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Point-in-time comparability audit of declared annual accounting data.
/// No ratio, ranking, security recommendation, price, trade or promotion is produced.
/// Neither a declared source fingerprint nor a predeclared roster authenticates the underlying data.
/// </summary>
public static class RacFundamentalPanelAudit
{
    private const int MaxUniverse = 1000;
    private const int MaxRevisions = 10000;
    private const decimal MaxAbsoluteAmount = 1_000_000_000_000_000m;

    public enum MonetaryScale { Units = 1, Thousands = 2, Millions = 3 }
    public enum AccountingBasis { IfrsConsolidated = 1, IfrsStandalone = 2, Other = 3 }

    public sealed record PanelRequest(DateTimeOffset AsOfUtc, DateTimeOffset UniverseDeclaredUtc,
        DateOnly CurrentFiscalYearEnd, TimeSpan MaxCatalogAge, int MaxFiscalAgeDays,
        IReadOnlyList<RacInstrumentIdentity> ExpectedUniverse);

    public sealed record StatementRevision(RacInstrumentIdentity Identity, DateOnly FiscalYearStart,
        DateOnly FiscalYearEnd, long Revision, string SourceId, string SourceEvidenceSha256,
        DateTimeOffset PublishedUtc, DateTimeOffset AvailableUtc, string Currency,
        MonetaryScale Scale, AccountingBasis Basis, decimal? Revenue, decimal? NetIncome,
        decimal? BookEquity, decimal? OperatingCashFlow, decimal? DividendsPaid);

    public sealed record Row(RacInstrumentIdentity Identity, StatementRevision? Current, StatementRevision? Prior,
        IReadOnlyList<string> Findings)
    {
        public bool Comparable => Findings.Count == 0;
        public bool TradingAuthorized => false;
    }

    public sealed record Report(DateTimeOffset AsOfUtc, DateTimeOffset UniverseDeclaredUtc,
        DateOnly CurrentFiscalYearEnd, DateOnly PriorFiscalYearEnd, IReadOnlyList<Row> Rows,
        string CatalogEvidenceSha256, string EvidenceSha256)
    {
        public int ExpectedCount => Rows.Count;
        public int ComparableCount => Rows.Count(x => x.Comparable);
        public bool AllComparable => ExpectedCount > 0 && ComparableCount == ExpectedCount;
        public string Status => AllComparable ? "DATA_COMPARABLE" : "INCOMPLETE_PANEL";
        public bool TradingAuthorized => false;
        public bool PromotionAuthorized => false;
        public bool ExecutionAuthorized => false;
    }

    public static Report Build(PanelRequest request, IReadOnlyList<RacInstrumentRevision> catalogRevisions,
        IReadOnlyList<StatementRevision> statements)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(catalogRevisions);
        ArgumentNullException.ThrowIfNull(statements);
        var asOf = request.AsOfUtc.ToUniversalTime();
        var declared = request.UniverseDeclaredUtc.ToUniversalTime();
        var cutoffDate = DateOnly.FromDateTime(asOf.UtcDateTime);
        var current = request.CurrentFiscalYearEnd;
        if (asOf == default || declared == default || declared > asOf ||
            current.Year <= 2 || current >= cutoffDate ||
            request.MaxCatalogAge <= TimeSpan.Zero || request.MaxCatalogAge > TimeSpan.FromDays(365) ||
            request.MaxFiscalAgeDays is < 1 or > 730 ||
            request.ExpectedUniverse is null || request.ExpectedUniverse.Count is < 1 or > MaxUniverse ||
            catalogRevisions.Count > MaxRevisions || statements.Count > MaxRevisions ||
            catalogRevisions.Any(x => x is null) || statements.Any(x => x is null))
            throw new ArgumentException("Invalid historical panel boundary.");

        var prior = current.AddYears(-1);
        var universe = new HashSet<RacInstrumentIdentity>();
        foreach (var identity in request.ExpectedUniverse)
            if (!ValidIdentity(identity) || !universe.Add(identity))
                throw new ArgumentException("Invalid or duplicate expected equity identity.");

        // Keep same-listing conflicting metadata for the catalogue's own conflict gate.
        // Unrelated listings cannot change this panel's historical digest.
        var listingKeys = universe.Select(x => (x.Market, x.Symbol)).ToHashSet();
        if (catalogRevisions.Any(x => x.AvailableUtc <= asOf && x.Identity is null))
            throw new ArgumentException("Invalid known catalogue identity.");
        var catalog = RacInstrumentCatalog.Build(catalogRevisions.Where(x =>
            x.Identity is not null && listingKeys.Contains((x.Identity.Market, x.Identity.Symbol))).ToArray(),
            asOf, request.MaxCatalogAge);

        // Filter unavailable rows BEFORE validating their contents. A later correction,
        // even malformed, cannot influence a historical view, its status or fingerprint.
        var known = statements.Where(x => x.AvailableUtc <= asOf)
            .Select(x => x with
            {
                PublishedUtc = x.PublishedUtc.ToUniversalTime(),
                AvailableUtc = x.AvailableUtc.ToUniversalTime()
            }).ToArray();
        foreach (var row in known)
            Validate(row, universe, current, prior);

        var canonical = known.Distinct().ToArray();
        var groups = canonical.GroupBy(x => (x.Identity, x.FiscalYearEnd))
            .ToDictionary(x => x.Key, x => x.ToArray());
        var rows = new List<Row>();
        bool stale = cutoffDate.DayNumber - current.DayNumber > request.MaxFiscalAgeDays;

        foreach (var identity in universe.OrderBy(x => x.Symbol, StringComparer.Ordinal))
        {
            var findings = new List<string>();
            var listing = catalog.Resolve(identity);
            if (listing is null)
                findings.Add("CATALOG_EVIDENCE_MISSING");
            else if (!listing.MetadataComplete)
                findings.Add("CATALOG_EVIDENCE_INCOMPLETE");
            if (stale)
                findings.Add("FISCAL_PERIOD_STALE");

            var latest = Select(groups.GetValueOrDefault((identity, current)), "CURRENT", findings);
            var previous = Select(groups.GetValueOrDefault((identity, prior)), "PRIOR", findings);

            if (latest is not null) Assess(latest, "CURRENT", findings);
            if (previous is not null) Assess(previous, "PRIOR", findings);
            rows.Add(new(identity, latest, previous, Array.AsReadOnly(findings.ToArray())));
        }

        // Canonical record representations preserve null/zero distinctions, normalize decimal
        // scale and UTC, and sort complete payloads even for known conflicting revisions.
        var canonicalStatements = canonical.Select(CanonicalStatement).Order(StringComparer.Ordinal).ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_FUNDAMENTAL_PANEL_V1",
            AsOfUtc = asOf,
            UniverseDeclaredUtc = declared,
            CurrentFiscalYearEnd = current,
            PriorFiscalYearEnd = prior,
            MaxCatalogAgeTicks = request.MaxCatalogAge.Ticks,
            request.MaxFiscalAgeDays,
            Expected = universe.OrderBy(x => x.Symbol, StringComparer.Ordinal).ToArray(),
            CatalogEvidenceSha256 = catalog.EvidenceSha256,
            KnownStatements = canonicalStatements
        })));

        return new(asOf, declared, current, prior, Array.AsReadOnly(rows.ToArray()),
            catalog.EvidenceSha256, digest);
    }

    private static StatementRevision? Select(StatementRevision[]? rows, string prefix, List<string> findings)
    {
        if (rows is null || rows.Length == 0)
        {
            findings.Add(prefix + "_FILING_MISSING");
            return null;
        }

        if (rows.GroupBy(x => x.Revision).Any(x => x.Count() != 1))
        {
            findings.Add(prefix + "_CONFLICTING_REVISION");
            return null;
        }

        var ordered = rows.OrderBy(x => x.Revision).ToArray();
        for (int i = 1; i < ordered.Length; i++)
        {
            var previous = ordered[i - 1];
            var current = ordered[i];
            if (current.PublishedUtc < previous.PublishedUtc || current.AvailableUtc < previous.AvailableUtc ||
                current.PublishedUtc == previous.PublishedUtc && current.AvailableUtc == previous.AvailableUtc)
            {
                findings.Add(prefix + "_REVISION_CHRONOLOGY_INVALID");
                return null;
            }
        }
        return ordered[^1];
    }

    private static void Assess(StatementRevision row, string prefix, List<string> findings)
    {
        if (row.Revenue is null || row.NetIncome is null || row.BookEquity is null ||
            row.OperatingCashFlow is null || row.DividendsPaid is null)
            findings.Add(prefix + "_MISSING_FIELDS");
        if (row.Currency != "BRL")
            findings.Add(prefix + "_CURRENCY_NOT_COMPARABLE");
        if (row.Scale != MonetaryScale.Units)
            findings.Add(prefix + "_SCALE_NOT_COMPARABLE");
        if (row.Basis != AccountingBasis.IfrsConsolidated)
            findings.Add(prefix + "_ACCOUNTING_BASIS_NOT_COMPARABLE");
    }

    private static void Validate(StatementRevision row, HashSet<RacInstrumentIdentity> universe,
        DateOnly current, DateOnly prior)
    {
        if (!ValidIdentity(row.Identity) || !universe.Contains(row.Identity) ||
            row.FiscalYearEnd != current && row.FiscalYearEnd != prior ||
            row.FiscalYearStart != row.FiscalYearEnd.AddYears(-1).AddDays(1) ||
            row.Revision <= 0 || !ValidSource(row.SourceId) ||
            row.SourceEvidenceSha256 is not { Length: 64 } ||
            row.SourceEvidenceSha256.Any(c => !(c is >= '0' and <= '9' or >= 'A' and <= 'F')) ||
            row.PublishedUtc == default || row.AvailableUtc == default ||
            DateOnly.FromDateTime(row.PublishedUtc.UtcDateTime) <= row.FiscalYearEnd ||
            row.AvailableUtc < row.PublishedUtc ||
            row.Currency is not { Length: 3 } || !row.Currency.All(c => c is >= 'A' and <= 'Z') ||
            !Enum.IsDefined(row.Scale) || !Enum.IsDefined(row.Basis) ||
            row.Revenue < 0m || row.DividendsPaid < 0m ||
            new[] { row.Revenue, row.NetIncome, row.BookEquity, row.OperatingCashFlow, row.DividendsPaid }
                .Any(x => x is < -MaxAbsoluteAmount or > MaxAbsoluteAmount))
            throw new ArgumentException("Invalid scoped annual financial statement evidence.");
    }

    private static bool ValidIdentity(RacInstrumentIdentity? identity) =>
        identity is not null && identity.Market == "B3" && identity.AssetClass == RacAssetClass.Equity &&
        identity.QuoteCurrency == "BRL" && identity.BaseAsset is null &&
        identity.Symbol is { Length: >= 2 and <= 32 } &&
        identity.Symbol.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9');

    private static bool ValidSource(string? source) =>
        source is { Length: > 0 and <= 80 } &&
        source.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static string? Amount(decimal? value) => value?.ToString("G29", CultureInfo.InvariantCulture);

    private static string CanonicalStatement(StatementRevision statement) =>
        JsonSerializer.Serialize(new
        {
            statement.Identity,
            statement.FiscalYearStart,
            statement.FiscalYearEnd,
            statement.Revision,
            statement.SourceId,
            statement.SourceEvidenceSha256,
            statement.PublishedUtc,
            statement.AvailableUtc,
            statement.Currency,
            statement.Scale,
            statement.Basis,
            Revenue = Amount(statement.Revenue),
            NetIncome = Amount(statement.NetIncome),
            BookEquity = Amount(statement.BookEquity),
            OperatingCashFlow = Amount(statement.OperatingCashFlow),
            DividendsPaid = Amount(statement.DividendsPaid)
        });
}
