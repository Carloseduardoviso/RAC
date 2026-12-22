using System.Security.Cryptography;
using System.Text.Json;
using RAC.Domain;

namespace RAC.Application;

public sealed record RacExternalListingKey(string Provider, BrokerEnvironment Environment,
    string Venue, string ExternalSymbol);

public sealed record RacExternalListingRevision(RacExternalListingKey Key, long Version,
    RacInstrumentIdentity Target, long TargetVersion, string SourceId, string SourceSha256,
    DateTimeOffset ObservedUtc, DateTimeOffset AvailableUtc, DateTimeOffset EffectiveFromUtc,
    DateTimeOffset? EffectiveUntilUtc);

public sealed record RacExternalListingMatch(RacExternalListingRevision Revision, RacCatalogInstrument Instrument)
{
    public bool OperationallyVerified => false;
    public bool TradingAuthorized => false;
}

public sealed class RacExternalListingMapSnapshot
{
    private readonly Dictionary<RacExternalListingKey, RacExternalListingMatch> _matches;

    internal RacExternalListingMapSnapshot(DateTimeOffset asOfUtc, string catalogDigest,
        IReadOnlyList<RacExternalListingMatch> matches, IReadOnlyList<string> findings, string evidenceSha256)
    {
        AsOfUtc = asOfUtc;
        CatalogDigest = catalogDigest;
        Matches = Array.AsReadOnly(matches.ToArray());
        Findings = Array.AsReadOnly(findings.ToArray());
        EvidenceSha256 = evidenceSha256;
        _matches = Matches.ToDictionary(x => x.Revision.Key);
    }

    public DateTimeOffset AsOfUtc { get; }
    public string CatalogDigest { get; }
    public IReadOnlyList<RacExternalListingMatch> Matches { get; }
    public IReadOnlyList<string> Findings { get; }
    public string EvidenceSha256 { get; }
    public bool TradingAuthorized => false;

    public RacExternalListingMatch? Resolve(RacExternalListingKey key) =>
        key is not null && _matches.TryGetValue(key, out var match) ? match : null;
}

/// <summary>
/// Offline mapping of PAPER public listing identifiers to exact, same-venue instrument metadata.
/// No connector, equivalence inference, pricing, reverse routing or authorization.
/// </summary>
public static class RacExternalListingMap
{
    private const int MaxRows = 10000;

    public static RacExternalListingMapSnapshot Build(RacInstrumentCatalogSnapshot catalog,
        IReadOnlyList<RacExternalListingRevision> rows, TimeSpan maxEvidenceAge)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count > MaxRows || maxEvidenceAge <= TimeSpan.Zero ||
            maxEvidenceAge > TimeSpan.FromDays(365) || !ValidDigest(catalog.EvidenceSha256) ||
            rows.Any(x => x is null))
            throw new ArgumentException("Invalid external listing map boundary.");
        var asOf = catalog.AsOfUtc.ToUniversalTime();
        // Only knowledge available at the exact catalogue snapshot boundary is considered.
        var known = rows.Where(x => x.AvailableUtc <= asOf).Select(x => x with
        {
            ObservedUtc = x.ObservedUtc.ToUniversalTime(),
            AvailableUtc = x.AvailableUtc.ToUniversalTime(),
            EffectiveFromUtc = x.EffectiveFromUtc.ToUniversalTime(),
            EffectiveUntilUtc = x.EffectiveUntilUtc?.ToUniversalTime()
        }).ToArray();
        foreach (var row in known) Validate(row);
        var canonical = known.Distinct()
            .OrderBy(x => x.Key.Provider, StringComparer.Ordinal)
            .ThenBy(x => x.Key.Environment)
            .ThenBy(x => x.Key.Venue, StringComparer.Ordinal)
            .ThenBy(x => x.Key.ExternalSymbol, StringComparer.Ordinal)
            .ThenBy(x => x.Version)
            .ThenBy(x => x.Target.Market, StringComparer.Ordinal)
            .ThenBy(x => x.Target.Symbol, StringComparer.Ordinal)
            .ThenBy(x => x.Target.AssetClass)
            .ThenBy(x => x.Target.QuoteCurrency, StringComparer.Ordinal)
            .ThenBy(x => x.Target.BaseAsset, StringComparer.Ordinal)
            .ThenBy(x => x.TargetVersion)
            .ThenBy(x => x.SourceId, StringComparer.Ordinal)
            .ThenBy(x => x.SourceSha256, StringComparer.Ordinal)
            .ThenBy(x => x.ObservedUtc).ThenBy(x => x.AvailableUtc)
            .ThenBy(x => x.EffectiveFromUtc).ThenBy(x => x.EffectiveUntilUtc).ToArray();
        var findings = new SortedSet<string>(StringComparer.Ordinal);
        var matches = new List<RacExternalListingMatch>();
        foreach (var group in canonical.GroupBy(x => x.Key))
        {
            var key = group.Key.Provider + ":" + group.Key.Venue + ":" + group.Key.ExternalSymbol;
            if (group.GroupBy(x => x.Version).Any(g => g.Count() != 1))
            {
                findings.Add("CONFLICTING_VERSION:" + key);
                continue;
            }
            var active = group.Where(x => x.EffectiveFromUtc <= asOf &&
                (x.EffectiveUntilUtc is null || asOf < x.EffectiveUntilUtc)).ToArray();
            if (active.Length == 0) continue;
            if (active.Length != 1)
            {
                findings.Add("AMBIGUOUS_EFFECTIVE_MAPPING:" + key);
                continue;
            }
            var revision = active[0];
            if (asOf - revision.ObservedUtc > maxEvidenceAge)
            {
                findings.Add("STALE_MAPPING:" + key);
                continue;
            }
            var target = catalog.Resolve(revision.Target);
            if (target is null || !target.MetadataComplete)
            {
                findings.Add("TARGET_METADATA_UNAVAILABLE:" + key);
                continue;
            }
            if (target.Revision.Version != revision.TargetVersion)
            {
                findings.Add("TARGET_VERSION_MISMATCH:" + key);
                continue;
            }
            matches.Add(new(revision, target));
        }
        if (matches.Count == 0) findings.Add("NO_EFFECTIVE_MAPPINGS");
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_EXTERNAL_LISTING_MAP_V1", AsOfUtc = asOf, Catalog = catalog.EvidenceSha256,
            MaxEvidenceAgeTicks = maxEvidenceAge.Ticks, KnownMappings = canonical
        })));
        return new(asOf, catalog.EvidenceSha256, matches, findings.ToArray(), digest);
    }

    private static void Validate(RacExternalListingRevision row)
    {
        var key = row.Key;
        var target = row.Target;
        if (key is null || target is null || !BrokerAccountScope.IsProviderId(key.Provider) ||
            key.Environment != BrokerEnvironment.Paper || !BrokerAccountScope.IsProviderId(key.Venue) ||
            key.Venue != target.Market || !ValidExternalSymbol(key.ExternalSymbol) ||
            !Enum.IsDefined(target.AssetClass) || !Code(target.Symbol, 2, 32) ||
            !Code(target.QuoteCurrency, 3, 8) || target.BaseAsset is not null && !Code(target.BaseAsset, 2, 20) ||
            row.Version <= 0 || row.TargetVersion <= 0 ||
            row.SourceId is not { Length: > 0 and <= 80 } ||
            row.SourceId.Any(c => c is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-')) ||
            !ValidDigest(row.SourceSha256) || row.ObservedUtc == default || row.AvailableUtc == default ||
            row.EffectiveFromUtc == default || row.ObservedUtc > row.AvailableUtc ||
            row.EffectiveUntilUtc <= row.EffectiveFromUtc)
            throw new ArgumentException("Invalid external listing revision.");
    }

    private static bool ValidExternalSymbol(string? value) => value is { Length: > 0 and <= 64 } &&
        value[0] is >= 'A' and <= 'Z' or >= '0' and <= '9' &&
        value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-' or '.' or '/');

    private static bool Code(string? value, int min, int max) => value is not null &&
        value.Length >= min && value.Length <= max && value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9');

    private static bool ValidDigest(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
}
