using System.Text.Json;
using RAC.Application;
using Audit = RAC.Application.RacSyntheticSectorUniverseAudit;

namespace RAC.Tests;

public sealed class RacSyntheticSectorUniverseAuditTests
{
    private static readonly DateTimeOffset Cutoff = new(2026, 6, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Proof = new('A', 64);
    private static readonly RacInstrumentIdentity A = new("B3", "SYNTHA3", RacAssetClass.Equity, "BRL", null);
    private static readonly RacInstrumentIdentity B = A with { Symbol = "SYNTHA4" };
    private static readonly RacInstrumentIdentity C = A with { Symbol = "SYNTHB3" };
    private static readonly Audit.Request Request = new(Cutoff, Cutoff.AddDays(-30),
        TimeSpan.FromDays(30), TimeSpan.FromDays(30), [A, B, C], true);

    private static RacInstrumentRevision Instrument(RacInstrumentIdentity id) =>
        new(id, 1, "fixture_catalog", Proof, Cutoff.AddDays(-2), Cutoff.AddDays(-1),
            Cutoff.AddDays(-20), null, "fixture_calendar", 2, 0, .01m, 1m, 2);

    private static Audit.Classification Classify(RacInstrumentIdentity id, string issuer, string sector) =>
        new(id, 1, issuer, sector, "fixture_sector", Proof, Cutoff.AddDays(-2), Cutoff.AddDays(-1),
            Cutoff.AddDays(-20), null);

    private static readonly Audit.Classification First = Classify(A, "synthetic-issuer-a", "SECTOR_A");
    private static readonly Audit.Classification Second = Classify(B, "synthetic-issuer-a", "SECTOR_A");
    private static readonly Audit.Classification Third = Classify(C, "synthetic-issuer-b", "SECTOR_B");
    private static readonly RacInstrumentRevision[] Catalog = [Instrument(A), Instrument(B), Instrument(C)];

    private static Audit.Result Build(params Audit.Classification[] rows) => Audit.Build(Request, Catalog, rows);

    private static void AssertNoAuthority(Audit.Result result)
    {
        Assert.False(result.RankingAuthorized);
        Assert.False(result.PortfolioAllocationAuthorized);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.RecommendationProvided);
        Assert.False(result.IndependentEvidenceAuthenticated);
        Assert.False(result.SurvivorshipValidated);
    }

    private static void AssertIncomplete(Audit.Result result, int classified)
    {
        Assert.Equal("INCOMPLETE_SYNTHETIC_UNIVERSE", result.Status);
        Assert.Equal(3, result.ExpectedListingCount);
        Assert.Equal(classified, result.ClassifiedListingCount);
        Assert.Equal(3 - classified, result.UnclassifiedListingCount);
        Assert.Null(result.UniqueIssuerCount);
        Assert.Empty(result.Sectors);
        AssertNoAuthority(result);
    }

    [Fact]
    public void CountsExactSyntheticRosterAndUniqueIssuersWithoutWeighting()
    {
        var result = Build(Third, First, Second);
        Assert.Equal("SYNTHETIC_SECTOR_COVERAGE_ONLY", result.Status);
        Assert.Equal(3, result.ExpectedListingCount);
        Assert.Equal(3, result.ClassifiedListingCount);
        Assert.Equal(0, result.UnclassifiedListingCount);
        Assert.Equal(2, result.UniqueIssuerCount);
        Assert.Equal(2, result.Sectors.Count);
        Assert.Equal("SECTOR_A", result.Sectors[0].SectorCode);
        Assert.Equal(2, result.Sectors[0].ListingCount);
        Assert.Equal(1, result.Sectors[0].UniqueIssuerCount);
        Assert.Equal("SECTOR_B", result.Sectors[1].SectorCode);
        Assert.Equal(1, result.Sectors[1].ListingCount);
        Assert.Equal(1, result.Sectors[1].UniqueIssuerCount);
        Assert.Empty(result.Findings);
        AssertNoAuthority(result);
        var json = JsonSerializer.Serialize(result);
        foreach (var identifier in new[] { A.Symbol, B.Symbol, C.Symbol, First.IssuerId, Third.IssuerId, First.SourceId })
            Assert.DoesNotContain(identifier, json, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingClassificationOrCatalogCannotShrinkDenominatorOrPublishPartialSectorCounts()
    {
        AssertIncomplete(Build(First, Second), 2);
        AssertIncomplete(Audit.Build(Request, [Catalog[0], Catalog[1]], [First, Second, Third]), 2);
        AssertIncomplete(Audit.Build(Request, [Catalog[0], Catalog[1], Catalog[2] with { CalendarId = null }],
            [First, Second, Third]), 2);
        AssertIncomplete(Audit.Build(Request, [Catalog[0], Catalog[1], Catalog[2] with { ObservedUtc = Cutoff.AddDays(-31) }],
            [First, Second, Third]), 2);
    }

    [Fact]
    public void UnknownFutureRevisionCannotAffectPastResultOrFingerprint()
    {
        var reference = Build(First, Second, Third);
        var unavailable = Third with { Version = -7, IssuerId = "bad", SectorCode = "", AvailableUtc = Cutoff.AddSeconds(1) };
        var later = Build(First, Second, Third, unavailable);
        Assert.Equal(reference.EvidenceSha256, later.EvidenceSha256);
        Assert.Equal(reference.Status, later.Status);
        Assert.Equal(reference.Sectors.ToArray(), later.Sectors.ToArray());
    }

    [Fact]
    public void EffectiveIntervalsAreHalfOpenWithoutFallback()
    {
        var old = Third with { EffectiveUntilUtc = Cutoff };
        var next = Third with { Version = 2, SectorCode = "SECTOR_C", EffectiveFromUtc = Cutoff };
        AssertIncomplete(Build(First, Second, old), 2);
        var switched = Build(Second, old, First, next);
        Assert.Equal("SYNTHETIC_SECTOR_COVERAGE_ONLY", switched.Status);
        Assert.Contains(switched.Sectors, x => x.SectorCode == "SECTOR_C");
        Assert.DoesNotContain(switched.Sectors, x => x.SectorCode == "SECTOR_B");
    }

    [Fact]
    public void ConflictingVersionOverlappingIntervalAndStaleClassificationFailClosed()
    {
        AssertIncomplete(Build(First, Second, Third, Third with { SectorCode = "SECTOR_C" }), 2);
        AssertIncomplete(Build(First, Second, Third, Third with { Version = 2 }), 2);
        AssertIncomplete(Build(First, Second, Third with { ObservedUtc = Cutoff.AddDays(-31) }), 2);
    }

    [Fact]
    public void SameDeclaredIssuerCannotContributeToDifferentSectorRollups()
    {
        var inconsistent = Build(First, Second with { SectorCode = "SECTOR_C" }, Third);
        AssertIncomplete(inconsistent, 1);
        Assert.Contains("ISSUER_SECTOR_CONFLICT", inconsistent.Findings);
    }

    [Fact]
    public void CanonicalDigestBindsClassificationAndCatalogButIgnoresIdenticalDuplicateEvidence()
    {
        var original = Build(First, Second, Third);
        Assert.Equal(64, original.EvidenceSha256.Length);
        var offset = TimeSpan.FromHours(-3);
        var equivalent = Third with { ObservedUtc = Third.ObservedUtc.ToOffset(offset),
            AvailableUtc = Third.AvailableUtc.ToOffset(offset), EffectiveFromUtc = Third.EffectiveFromUtc.ToOffset(offset) };
        var permuted = Audit.Build(Request with { ExpectedUniverse = [C, A, B] },
            [Catalog[2], Catalog[1], Catalog[0]], [Second, First, First, equivalent]);
        Assert.Equal(original.EvidenceSha256, permuted.EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Build(First, Second, Third with { SourceEvidenceSha256 = new('B', 64) }).EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Audit.Build(Request,
            [Catalog[0], Catalog[1], Catalog[2] with { SourceEvidenceSha256 = new('B', 64) }],
            [First, Second, Third]).EvidenceSha256);
    }

    [Fact]
    public void RejectsNonSyntheticScopeMalformedKnownEvidenceAndRetrospectiveRoster()
    {
        Assert.Throws<ArgumentException>(() => Audit.Build(Request with { SyntheticMode = false }, Catalog, [First]));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request with { ExpectedUniverse = [A with { Symbol = "REAL3" }] }, [], []));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request with { ExpectedUniverse = [A, A] }, Catalog, [First]));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request with { UniverseDeclaredUtc = Cutoff.AddSeconds(1) }, Catalog, [First]));
        Assert.Throws<ArgumentException>(() => Build(First with { SourceEvidenceSha256 = "bad" }, Second, Third));
        Assert.Throws<ArgumentException>(() => Build(First with { IssuerId = "" }, Second, Third));
        Assert.Throws<ArgumentException>(() => Build(First with { ObservedUtc = Cutoff, AvailableUtc = Cutoff.AddSeconds(-1) }, Second, Third));
        Assert.Throws<ArgumentException>(() => Build(First with { EffectiveUntilUtc = First.EffectiveFromUtc }, Second, Third));
        Assert.Throws<ArgumentException>(() => Build(First, Second, Third with { Identity = C with { Symbol = "SYNTHX3" } }));
    }

    [Fact]
    public void DimensionsAndFreshnessPolicyAreBounded()
    {
        Assert.Throws<ArgumentException>(() => Audit.Build(Request with { ExpectedUniverse = [] }, [], []));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request with { ExpectedUniverse = Enumerable.Range(0, 1001)
            .Select(i => A with { Symbol = $"SYNTH{i}" }).ToArray() }, [], []));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request, Catalog, Enumerable.Repeat(First, 10001).ToArray()));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request, Enumerable.Repeat(Catalog[0], 10001).ToArray(), [First]));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request with { MaxClassificationAge = TimeSpan.Zero }, Catalog, [First]));
        Assert.Throws<ArgumentException>(() => Audit.Build(Request with { MaxClassificationAge = TimeSpan.FromDays(366) }, Catalog, [First]));
    }
}
