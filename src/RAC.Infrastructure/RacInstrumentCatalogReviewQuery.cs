using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

/// <summary>
/// Read-only projection of the global instrument archive. The caller must
/// authenticate the administrator first; this is not an account or ownership directory.
/// Uses only the configured connection and does not provision or grant archive access.
/// </summary>
public sealed class RacInstrumentCatalogReviewQuery(IDbContextFactory<RacDbContext> factory)
{
    public const int MaximumHistoryDays = 365;
    internal const int MaximumResponseRows = 1000;

    public sealed record Instrument(string Market, string Symbol, string AssetClass,
        string QuoteCurrency, string? BaseAsset, long Version, DateTimeOffset ObservedUtc,
        DateTimeOffset AvailableUtc, DateTimeOffset EffectiveFromUtc, DateTimeOffset? EffectiveUntilUtc,
        string? CalendarId, int? PricePrecision, int? QuantityPrecision, decimal? PriceTick,
        decimal? QuantityLot, int? SettlementBusinessDays, bool MetadataComplete, bool InitialScope,
        bool LegacyCryptoReferenceCompatible)
    {
        public bool OperationallyVerified => false;
        public bool TradingAuthorized => false;
    }

    public sealed record Summary(string Mode, string Status, DateTimeOffset AsOfUtc,
        long RecordedThroughId, int MaxEvidenceAgeDays, IReadOnlyList<Instrument> Instruments,
        IReadOnlyList<string> Findings, string EvidenceSha256)
    {
        public bool OperationallyVerified => false;
        public bool TradingAuthorized => false;
    }

    public sealed class InvalidQueryException : ArgumentException
    {
        public InvalidQueryException() : base("Invalid instrument archive history query.") { }
    }

    public async Task<Summary> ReadAsync(DateTimeOffset? requestedAsOfUtc, long? requestedWatermark,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        bool historical = requestedAsOfUtc.HasValue;
        if (historical != requestedWatermark.HasValue ||
            requestedWatermark is < 0 ||
            requestedAsOfUtc is { } at && (at > now || at < now.AddDays(-MaximumHistoryDays)))
            throw new InvalidQueryException();

        await using var db = await factory.CreateDbContextAsync(ct);
        // Extract only the configured connection from the factory. Do not log
        // or include it in any result, discover other credentials, or elevate.
        if (db.Database.GetDbConnection() is not SqlConnection configured)
            throw new InvalidOperationException("Instrument archive connection unavailable.");
        string connectionString;
        try
        {
            connectionString = new SqlConnectionStringBuilder(configured.ConnectionString).ConnectionString;
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("Instrument archive connection unavailable.");
        }
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Instrument archive connection unavailable.");

        var store = new RacInstrumentCatalogArchiveStore(() => new SqlConnection(connectionString));
        long watermark = requestedWatermark ?? await store.CaptureWatermarkAsync(ct);
        var asOf = (requestedAsOfUtc ?? now).ToUniversalTime();
        RacInstrumentCatalogArchiveStore.Snapshot archive;
        try
        {
            archive = await store.ReadAsync(asOf, watermark,
                TimeSpan.FromDays(MaximumHistoryDays), ct);
        }
        catch (ArgumentException) when (historical)
        {
            // Unknown watermark or out-of-range historical source date; no
            // fallback to the latest receipt or any other source.
            throw new InvalidQueryException();
        }
        catch (ArgumentException)
        {
            throw new InvalidDataException("Instrument archive snapshot unavailable.");
        }
        return Project(archive);
    }

    internal static Summary Project(RacInstrumentCatalogArchiveStore.Snapshot archive)
    {
        if (archive.Catalog.Instruments.Count > MaximumResponseRows ||
            archive.Catalog.Findings.Count > MaximumResponseRows)
            throw new InvalidDataException("Instrument archive response exceeds configured boundary.");

        var instruments = archive.Catalog.Instruments.Select(row =>
        {
            var revision = row.Revision;
            var identity = revision.Identity;
            return new Instrument(identity.Market, identity.Symbol, identity.AssetClass.ToString(),
                identity.QuoteCurrency, identity.BaseAsset, revision.Version, revision.ObservedUtc,
                revision.AvailableUtc, revision.EffectiveFromUtc, revision.EffectiveUntilUtc,
                revision.CalendarId, revision.PricePrecision, revision.QuantityPrecision,
                revision.PriceTick, revision.QuantityLot, revision.SettlementBusinessDays,
                row.MetadataComplete, row.InitialScope, row.LegacyCryptoReferenceCompatible);
        }).ToArray();
        return new("CATALOG_READ_ONLY", "CATALOG_REVIEW_ONLY", archive.Catalog.AsOfUtc,
            archive.RecordedThroughId, MaximumHistoryDays, Array.AsReadOnly(instruments),
            Array.AsReadOnly(archive.Catalog.Findings.ToArray()), archive.EvidenceSha256);
    }
}
