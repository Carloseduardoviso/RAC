using RAC.Application;
using RAC.Domain;

namespace RAC.Tests;

public sealed class RacExternalListingMapTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Digest = new('A', 64);
    private static readonly RacInstrumentIdentity Equity = new("B3", "FICT3", RacAssetClass.Equity, "BRL", null);
    private static readonly RacInstrumentIdentity Fund = new("B3", "FQTX11", RacAssetClass.RealEstateFund, "BRL", null);
    private static readonly RacExternalListingKey Key = new("SYNTH_A", BrokerEnvironment.Paper, "B3", "FICT3.X");
    private static readonly RacExternalListingKey Other = Key with { Provider = "SYNTH_B" };
    private static RacInstrumentRevision Instrument(RacInstrumentIdentity id, long version = 1) =>
        new(id, version, "synthetic-instrument", Digest, Now.AddDays(-3), Now.AddDays(-2),
            Now.AddDays(-4), null, "synthetic-clock", 2, 0, .01m, 1m, 2);
    private static RacInstrumentCatalogSnapshot Catalog(params RacInstrumentRevision[] revisions) =>
        RacInstrumentCatalog.Build(revisions.Length == 0 ? [Instrument(Equity), Instrument(Fund)] : revisions,
            Now, TimeSpan.FromDays(10));
    private static RacExternalListingRevision Mapping(RacExternalListingKey key, RacInstrumentIdentity target,
        long version = 1, long targetVersion = 1) => new(key, version, target, targetVersion,
            "synthetic-map", Digest, Now.AddDays(-2), Now.AddDays(-1), Now.AddDays(-3), null);
    private static RacExternalListingMapSnapshot Build(params RacExternalListingRevision[] maps) =>
        RacExternalListingMap.Build(Catalog(), maps, TimeSpan.FromDays(7));

    [Fact]
    public void ExactProviderVenueAndEnvironmentOnlyWithoutAnyActivation()
    {
        var snapshot = Build(Mapping(Key, Equity), Mapping(Other, Equity));
        Assert.Equal(Equity, snapshot.Resolve(Key)!.Revision.Target);
        Assert.Equal(Equity, snapshot.Resolve(Other)!.Revision.Target);
        Assert.Null(snapshot.Resolve(Key with { Provider = "SYNTH_C" }));
        Assert.Null(snapshot.Resolve(Key with { Venue = "BINANCE_SPOT" }));
        Assert.Null(snapshot.Resolve(Key with { ExternalSymbol = "FICT3" }));
        Assert.Null(snapshot.Resolve(Key with { Environment = BrokerEnvironment.Real }));
        Assert.False(snapshot.TradingAuthorized);
        Assert.False(snapshot.Resolve(Key)!.OperationallyVerified);
    }

    [Fact]
    public void FutureKnowledgeCannotLeakIntoPastSnapshotOrDigest()
    {
        var known = Mapping(Key, Equity);
        var future = Mapping(Key, Fund, 2) with { AvailableUtc = Now.AddHours(1) };
        var baseline = Build(known);
        var revised = Build(known, future);
        Assert.Equal(baseline.EvidenceSha256, revised.EvidenceSha256);
        Assert.Equal(known, revised.Resolve(Key)!.Revision);
        Assert.Equal(baseline.Findings, revised.Findings);
    }

    [Fact]
    public void IdenticalDuplicatesAreIdempotentButVersionConflictIsQuarantined()
    {
        var known = Mapping(Key, Equity);
        Assert.Equal(Build(known).EvidenceSha256, Build(known, known).EvidenceSha256);
        var conflict = Build(known, Mapping(Key, Fund), Mapping(Other, Equity));
        Assert.Null(conflict.Resolve(Key));
        Assert.NotNull(conflict.Resolve(Other));
        Assert.Contains(conflict.Findings, x => x.StartsWith("CONFLICTING_VERSION:", StringComparison.Ordinal));
        var ambiguous = Build(known, Mapping(Key, Fund, 2));
        Assert.Null(ambiguous.Resolve(Key));
        Assert.Contains(ambiguous.Findings, x => x.StartsWith("AMBIGUOUS_EFFECTIVE_MAPPING:", StringComparison.Ordinal));
    }

    [Fact]
    public void NoInferenceAcrossListingsCurrenciesOrTargetRevisions()
    {
        var missing = Build(Mapping(Key, Equity with { Symbol = "UNKN3" }));
        Assert.Null(missing.Resolve(Key));
        var mismatch = Build(Mapping(Key, Equity with { QuoteCurrency = "USD" }));
        Assert.Null(mismatch.Resolve(Key));
        var changed = RacExternalListingMap.Build(Catalog(Instrument(Equity, 2)),
            [Mapping(Key, Equity)], TimeSpan.FromDays(7));
        Assert.Null(changed.Resolve(Key));
        Assert.Contains(changed.Findings, x => x.StartsWith("TARGET_VERSION_MISMATCH:", StringComparison.Ordinal));
        Assert.Throws<ArgumentException>(() => Build(Mapping(Key with { Venue = "OTHER_EXCHANGE" }, Equity)));
    }

    [Fact]
    public void ExpiredStaleAndIncompleteEvidenceCannotResolveMapping()
    {
        var expired = Build(Mapping(Key, Equity) with { EffectiveUntilUtc = Now });
        Assert.Null(expired.Resolve(Key));
        var stale = Build(Mapping(Key, Equity) with { ObservedUtc = Now.AddDays(-8) });
        Assert.Null(stale.Resolve(Key));
        Assert.Contains(stale.Findings, x => x.StartsWith("STALE_MAPPING:", StringComparison.Ordinal));
        var incomplete = RacExternalListingMap.Build(Catalog(Instrument(Equity) with { CalendarId = null }),
            [Mapping(Key, Equity)], TimeSpan.FromDays(7));
        Assert.Null(incomplete.Resolve(Key));
    }

    [Fact]
    public void MalformedKnownMetadataRejectedAndCanonicalOrderingStable()
    {
        var known = Mapping(Key, Equity);
        Assert.Throws<ArgumentException>(() => Build(known with { SourceSha256 = "bad" }));
        Assert.Throws<ArgumentException>(() => Build(known with { ObservedUtc = Now }));
        Assert.Throws<ArgumentException>(() => Build(known with { Key = Key with { Environment = BrokerEnvironment.Testnet } }));
        Assert.Throws<ArgumentException>(() => Build(known with { Key = Key with { ExternalSymbol = "fict3.x" } }));
        Assert.Throws<ArgumentException>(() => Build(known with { Version = 0 }));
        Assert.Equal(Build(known, Mapping(Other, Equity)).EvidenceSha256,
            Build(Mapping(Other, Equity), known).EvidenceSha256);
    }
}
