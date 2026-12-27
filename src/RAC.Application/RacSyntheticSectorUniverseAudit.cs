using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Point-in-time coverage of a predeclared fictional B3/Equity roster.
/// No factor score, weighting, market performance, sector rotation, order,
/// source authentication or survivorship assertion.
/// </summary>
public static class RacSyntheticSectorUniverseAudit
{
    private const int MaxUniverse = 1000;
    private const int MaxRevisions = 10000;

    public sealed record Request(DateTimeOffset AsOfUtc, DateTimeOffset UniverseDeclaredUtc,
        TimeSpan MaxCatalogAge, TimeSpan MaxClassificationAge,
        IReadOnlyList<RacInstrumentIdentity> ExpectedUniverse, bool SyntheticMode);
    public sealed record Classification(RacInstrumentIdentity Identity, long Version, string IssuerId,
        string SectorCode, string SourceId, string SourceEvidenceSha256, DateTimeOffset ObservedUtc,
        DateTimeOffset AvailableUtc, DateTimeOffset EffectiveFromUtc, DateTimeOffset? EffectiveUntilUtc);
    public sealed record Sector(string SectorCode, int ListingCount, int UniqueIssuerCount);
    public sealed record Result(string Status, int ExpectedListingCount, int ClassifiedListingCount,
        int UnclassifiedListingCount, int? UniqueIssuerCount, IReadOnlyList<Sector> Sectors,
        IReadOnlyList<string> Findings, string EvidenceSha256)
    {
        public bool RankingAuthorized => false;
        public bool PortfolioAllocationAuthorized => false;
        public bool TradingAuthorized => false;
        public bool ExecutionAuthorized => false;
        public bool RecommendationProvided => false;
        public bool IndependentEvidenceAuthenticated => false;
        public bool SurvivorshipValidated => false;
    }

    public static Result Build(Request request, IReadOnlyList<RacInstrumentRevision> catalogRevisions,
        IReadOnlyList<Classification> classifications)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ExpectedUniverse is null || catalogRevisions is null || classifications is null)
            throw new ArgumentException("Missing declared synthetic population.");

        var roster = Snapshot(request.ExpectedUniverse, 1, MaxUniverse);
        var catalogInput = Snapshot(catalogRevisions, 0, MaxRevisions);
        var classificationInput = Snapshot(classifications, 0, MaxRevisions);
        var asOf = request.AsOfUtc.ToUniversalTime();
        var declared = request.UniverseDeclaredUtc.ToUniversalTime();
        if (!request.SyntheticMode || asOf == default || declared == default || declared > asOf ||
            !ValidAge(request.MaxCatalogAge) || !ValidAge(request.MaxClassificationAge) ||
            roster.Any(x => !ValidIdentity(x)) || roster.Distinct().Count() != roster.Length ||
            catalogInput.Any(x => x is null) || classificationInput.Any(x => x is null))
            throw new ArgumentException("Invalid fictional universe boundary.");
        roster = roster.OrderBy(x => x.Symbol, StringComparer.Ordinal).ToArray();
        var expected = roster.ToHashSet();
        var listingKeys = roster.Select(x => (x.Market, x.Symbol)).ToHashSet();

        // Unavailable revisions cannot change past coverage or its fingerprint.
        // Keep known same-listing metadata collisions for the catalog's gate.
        var knownCatalog = catalogInput.Where(x => x.AvailableUtc <= asOf).ToArray();
        if (knownCatalog.Any(x => x.Identity is null ||
            !listingKeys.Contains((x.Identity.Market, x.Identity.Symbol))))
            throw new ArgumentException("Known synthetic catalog evidence is outside the declared roster.");
        var catalog = RacInstrumentCatalog.Build(knownCatalog, asOf, request.MaxCatalogAge);

        var known = classificationInput.Where(x => x.AvailableUtc <= asOf)
            .Select(x => x with
            {
                ObservedUtc = x.ObservedUtc.ToUniversalTime(),
                AvailableUtc = x.AvailableUtc.ToUniversalTime(),
                EffectiveFromUtc = x.EffectiveFromUtc.ToUniversalTime(),
                EffectiveUntilUtc = x.EffectiveUntilUtc?.ToUniversalTime()
            }).ToArray();
        foreach (var item in known)
            if (item.Identity is null || !expected.Contains(item.Identity) || item.Version <= 0 ||
                !RacTreasuryPlanning.ValidId(item.IssuerId) ||
                !item.IssuerId.StartsWith("synthetic-", StringComparison.Ordinal) ||
                item.IssuerId.Length <= "synthetic-".Length || !ValidSector(item.SectorCode) ||
                !ValidSource(item.SourceId) || !ValidProof(item.SourceEvidenceSha256) ||
                item.ObservedUtc == default || item.AvailableUtc == default ||
                item.EffectiveFromUtc == default || item.ObservedUtc > item.AvailableUtc ||
                item.EffectiveUntilUtc <= item.EffectiveFromUtc)
                throw new ArgumentException("Invalid known synthetic classification evidence.");

        var canonical = known.Distinct().OrderBy(x => x.Identity.Symbol, StringComparer.Ordinal)
            .ThenBy(x => x.Version).ThenBy(x => x.IssuerId, StringComparer.Ordinal)
            .ThenBy(x => x.SectorCode, StringComparer.Ordinal).ThenBy(x => x.SourceId, StringComparer.Ordinal)
            .ThenBy(x => x.SourceEvidenceSha256, StringComparer.Ordinal).ThenBy(x => x.ObservedUtc)
            .ThenBy(x => x.AvailableUtc).ThenBy(x => x.EffectiveFromUtc)
            .ThenBy(x => x.EffectiveUntilUtc).ToArray();
        var revisionGroups = canonical.ToLookup(x => x.Identity);
        var findings = new SortedSet<string>(StringComparer.Ordinal);
        var selected = new List<Classification>();
        foreach (var identity in roster)
        {
            var rows = revisionGroups[identity];
            if (rows.GroupBy(x => x.Version).Any(g => g.Count() != 1))
            {
                findings.Add("CONFLICTING_CLASSIFICATION_VERSION");
                continue;
            }
            var active = rows.Where(x => x.EffectiveFromUtc <= asOf &&
                (x.EffectiveUntilUtc is null || asOf < x.EffectiveUntilUtc)).ToArray();
            if (active.Length != 1)
            {
                findings.Add(active.Length == 0 ? "MISSING_EFFECTIVE_CLASSIFICATION" :
                    "AMBIGUOUS_EFFECTIVE_CLASSIFICATION");
                continue;
            }
            if (asOf - active[0].ObservedUtc > request.MaxClassificationAge)
            {
                findings.Add("STALE_CLASSIFICATION");
                continue;
            }
            selected.Add(active[0]);
        }

        // An issuer appearing with discordant effective sectors cannot be counted
        // in either group, even if a listing's catalog metadata is missing.
        var conflictingIssuers = selected.GroupBy(x => x.IssuerId, StringComparer.Ordinal)
            .Where(g => g.Select(x => x.SectorCode).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        if (conflictingIssuers.Count > 0)
            findings.Add("ISSUER_SECTOR_CONFLICT");
        var catalogEligible = new HashSet<RacInstrumentIdentity>();
        foreach (var identity in roster)
        {
            var item = catalog.Resolve(identity);
            if (item is null || !item.MetadataComplete)
                findings.Add("CATALOG_EVIDENCE_MISSING_OR_INCOMPLETE");
            else
                catalogEligible.Add(identity);
        }
        var classified = selected.Where(x => !conflictingIssuers.Contains(x.IssuerId) &&
            catalogEligible.Contains(x.Identity)).ToArray();
        var complete = classified.Length == roster.Length && findings.Count == 0;
        var sectors = complete ? classified.GroupBy(x => x.SectorCode, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new Sector(g.Key, g.Count(),
                g.Select(x => x.IssuerId).Distinct(StringComparer.Ordinal).Count())).ToArray() :
            Array.Empty<Sector>();

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_SECTOR_UNIVERSE_V1", AsOfUtc = asOf, UniverseDeclaredUtc = declared,
            MaxCatalogAgeTicks = request.MaxCatalogAge.Ticks,
            MaxClassificationAgeTicks = request.MaxClassificationAge.Ticks,
            request.SyntheticMode, ExpectedUniverse = roster, CatalogEvidenceSha256 = catalog.EvidenceSha256,
            KnownClassifications = canonical
        })));
        return new(complete ? "SYNTHETIC_SECTOR_COVERAGE_ONLY" : "INCOMPLETE_SYNTHETIC_UNIVERSE",
            roster.Length, classified.Length, roster.Length - classified.Length,
            complete ? classified.Select(x => x.IssuerId).Distinct(StringComparer.Ordinal).Count() : null,
            Array.AsReadOnly(sectors), Array.AsReadOnly(findings.ToArray()), digest);
    }

    private static bool ValidAge(TimeSpan age) => age > TimeSpan.Zero && age <= TimeSpan.FromDays(365);
    private static bool ValidIdentity(RacInstrumentIdentity? x) =>
        x is { Market: "B3", AssetClass: RacAssetClass.Equity, QuoteCurrency: "BRL", BaseAsset: null } &&
        x.Symbol is { Length: > 5 and <= 32 } &&
        x.Symbol.StartsWith("SYNTH", StringComparison.Ordinal) &&
        x.Symbol.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9');
    private static bool ValidSector(string? code) => code is { Length: > 7 and <= 32 } &&
        code.StartsWith("SECTOR_", StringComparison.Ordinal) &&
        code.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
    private static bool ValidSource(string? source) => source is { Length: > 0 and <= 80 } &&
        source.StartsWith("fixture_", StringComparison.Ordinal) &&
        source.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');
    private static bool ValidProof(string? proof) => proof is { Length: 64 } &&
        proof.All(c => c is >= 'A' and <= 'F' or >= '0' and <= '9');

    private static T[] Snapshot<T>(IReadOnlyList<T> source, int minimum, int maximum)
    {
        var count = source.Count;
        if (count < minimum || count > maximum)
            throw new ArgumentException("Invalid synthetic universe dimensions.");
        var result = new T[count];
        try
        {
            for (var i = 0; i < count; i++)
                result[i] = source[i];
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ArgumentException("Declared population changed.");
        }
        catch (IndexOutOfRangeException)
        {
            throw new ArgumentException("Declared population changed.");
        }
        if (source.Count != count)
            throw new ArgumentException("Declared population changed.");
        return result;
    }
}
