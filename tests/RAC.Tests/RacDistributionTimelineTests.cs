using RAC.Application;
using Xunit;

namespace RAC.Tests;

public sealed class RacDistributionTimelineTests
{
    private static readonly DateTimeOffset Cutoff = new(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly RacInstrumentIdentity Equity = new("B3", "FIXT3", RacAssetClass.Equity, "BRL", null);
    private static readonly RacInstrumentIdentity Fund = new("B3", "FIXT11", RacAssetClass.RealEstateFund, "BRL", null);
    private static readonly DateOnly Record = new(2026, 1, 12);
    private static readonly DateOnly Payment = new(2026, 1, 30);
    private const string Sha = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private static RacInstrumentRevision Listing(RacInstrumentIdentity identity) => new(identity, 1, "fixture_catalog", Sha,
        Cutoff.AddDays(-10), Cutoff.AddDays(-10), Cutoff.AddDays(-10), null, "fixture_calendar", 2, 0, .01m, 1m, 2);

    private static RacDistributionRevision Event(RacInstrumentIdentity? identity = null, string id = "fixture_event",
        long revision = 1, RacDistributionState state = RacDistributionState.Estimated, decimal? amount = .2m)
    {
        var instrument = identity ?? Equity;
        return new(instrument, 1, id, revision, "fixture_source", Sha,
            instrument.AssetClass == RacAssetClass.RealEstateFund ? RacDistributionKind.FundIncome : RacDistributionKind.Dividend,
            state, amount, Record, Payment, Cutoff.AddDays(-4).AddDays(revision), Cutoff.AddDays(-4).AddDays(revision));
    }

    private static RacDistributionTimelineSnapshot Build(params RacDistributionRevision[] events) =>
        RacDistributionTimeline.Build([Listing(Equity), Listing(Fund)], events, Cutoff, TimeSpan.FromDays(30));

    [Fact]
    public void EstimatesAnnouncementsAndCancellationAreDistinctAndNeverAuthorizeAnything()
    {
        var result = Build(Event(), Event(Fund, "fixture_fund", state: RacDistributionState.Announced),
            Event(id: "fixture_canceled"), Event(id: "fixture_canceled", revision: 2,
                state: RacDistributionState.Canceled, amount: null) with { RecordDate = null, PaymentDate = null });
        Assert.Equal(3, result.Events.Count);
        Assert.Equal(RacDistributionState.Estimated, Assert.Single(result.Events, x => x.EventId == "fixture_event").State);
        Assert.Equal(RacDistributionState.Announced, Assert.Single(result.Events, x => x.EventId == "fixture_fund").State);
        Assert.Null(Assert.Single(result.Events, x => x.EventId == "fixture_canceled").DeclaredAmountPerUnit);
        Assert.False(result.ListingVerified);
        Assert.False(result.SourceVerified);
        Assert.False(result.EntitlementVerified);
        Assert.False(result.ReceiptVerified);
        Assert.False(result.SustainabilityVerified);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void FutureRevisionCannotChangeEarlierReportOrDigestEvenIfFuturePayloadInvalid()
    {
        var item = Event();
        var future = Event(revision: 2, state: RacDistributionState.Announced) with
            { AvailableUtc = Cutoff.AddSeconds(1), ObservedUtc = Cutoff.AddDays(2), DeclaredAmountPerUnit = -1 };
        var prior = Build(item);
        var result = Build(future, item, item);
        Assert.Equal(prior.EvidenceSha256, result.EvidenceSha256);
        Assert.Equal(prior.Events.ToArray(), result.Events.ToArray());
    }

    [Fact]
    public void VersionConflictBlocksOnlyAffectedEventAndNoFallback()
    {
        var first = Event();
        var announced = Event(revision: 2, state: RacDistributionState.Announced);
        var result = Build(first, announced, announced with { DeclaredAmountPerUnit = .3m }, Event(Fund, "fund_fixture"));
        Assert.Single(result.Events);
        Assert.Equal(Fund, result.Events[0].Identity);
        Assert.Contains(result.Findings, x => x.StartsWith("CONFLICTING_REVISION:", StringComparison.Ordinal));
    }

    [Fact]
    public void RevisionGapAndResurrectionAfterCancellationAreNotSelected()
    {
        var canceled = Event(revision: 2, state: RacDistributionState.Canceled, amount: null) with { RecordDate = null, PaymentDate = null };
        var result = Build(Event(), canceled, Event(revision: 3, state: RacDistributionState.Announced),
            Event(id: "gap", revision: 2));
        Assert.Empty(result.Events);
        Assert.Contains(result.Findings, x => x.StartsWith("INVALID_REVISION_CHAIN:", StringComparison.Ordinal));
    }

    [Fact]
    public void CatalogIdentityVersionAndStalenessDoNotSilentlyFallback()
    {
        var wrongClass = Equity with { AssetClass = RacAssetClass.RealEstateFund };
        var result = Build(Event() with { InstrumentVersion = 2 }, Event(wrongClass, "wrong_class"),
            Event(id: "stale") with { ObservedUtc = Cutoff.AddDays(-31), AvailableUtc = Cutoff.AddDays(-31) });
        Assert.Empty(result.Events);
        Assert.Contains(result.Findings, x => x.StartsWith("UNRESOLVED_INSTRUMENT:", StringComparison.Ordinal));
        Assert.Contains(result.Findings, x => x.StartsWith("STALE_EVIDENCE:", StringComparison.Ordinal));
    }

    [Fact]
    public void EvidenceMustBeCanonicalAndCompleteWithoutInferringDatesOrAmounts()
    {
        Assert.Throws<ArgumentException>(() => Build(Event() with { SourceSha256 = Sha.ToLowerInvariant() }));
        Assert.Throws<ArgumentException>(() => Build(Event() with { PaymentDate = Record.AddDays(-1) }));
        Assert.Throws<ArgumentException>(() => Build(Event(state: RacDistributionState.Announced, amount: null)));
        Assert.Throws<ArgumentException>(() => Build(Event() with { Kind = RacDistributionKind.FundIncome }));
        Assert.Throws<ArgumentException>(() => Build(Event() with { ObservedUtc = Cutoff, AvailableUtc = Cutoff.AddSeconds(-1) }));
        Assert.Throws<ArgumentException>(() => Build(Event() with { DeclaredAmountPerUnit = 0m }));
        var unknownDates = Build(Event(amount: null) with { RecordDate = null, PaymentDate = null });
        Assert.Null(Assert.Single(unknownDates.Events).DeclaredAmountPerUnit);
        Assert.Null(unknownDates.Events[0].RecordDate);
    }

    [Fact]
    public void CanonicalReplayRejectsSourceOrKindMutationAndNonMonotoneKnowledge()
    {
        var a=Event(id: "a");var b=Event(id: "b");var a2=Event(id: "a",revision: 2,state: RacDistributionState.Announced);
        Assert.Equal(Build(a,b,a2).EvidenceSha256, Build(a2,b,a,a).EvidenceSha256);
        Assert.Equal(Build(a).EvidenceSha256, Build(a with { DeclaredAmountPerUnit = .200m }).EvidenceSha256);
        foreach(var change in new[] { a2 with { SourceId = "other" }, a2 with { Kind = RacDistributionKind.InterestOnCapital },
            a2 with { ObservedUtc = a.ObservedUtc.AddSeconds(-1), AvailableUtc = a.AvailableUtc.AddSeconds(-1) } })
        {
            var report=Build(a,change);
            Assert.Empty(report.Events);
            Assert.Contains(report.Findings, x => x.StartsWith("INVALID_REVISION_CHAIN:",StringComparison.Ordinal));
        }
    }
    [Fact]
    public void SameEventReferenceAcrossAssetsIsScopedAndNeverConsolidated()
    {
        var result=Build(Event(),Event(Fund));
        Assert.Equal(2,result.Events.Count);
        Assert.Contains(result.Events,x=>x.Identity==Equity);
        Assert.Contains(result.Events,x=>x.Identity==Fund);
    }

    [Fact]
    public void AnnouncementCannotDowngradeAndStaleLatestCannotFallback()
    {
        var a=Event(state:RacDistributionState.Announced);
        Assert.Empty(Build(a,Event(revision:2)).Events);
        var old=Cutoff.AddDays(-31);
        var first=Event() with { ObservedUtc=old.AddDays(-1),AvailableUtc=old.AddDays(-1) };
        var correction=Event(revision:2,state:RacDistributionState.Announced) with { ObservedUtc=old,AvailableUtc=old };
        var report=Build(first,correction);
        Assert.Empty(report.Events);
        Assert.Contains(report.Findings,x=>x.StartsWith("STALE_EVIDENCE:",StringComparison.Ordinal));
    }

    [Fact]
    public void ScopeAndInputBoundsFailClosed()
    {
        Assert.Throws<ArgumentException>(()=>Build(Event() with { Identity=Equity with { QuoteCurrency="USD" } }));
        Assert.Throws<ArgumentException>(()=>Build(Event() with { Identity=Equity with { AssetClass=RacAssetClass.ExchangeTradedFund } }));
        Assert.Throws<ArgumentException>(()=>Build(Event() with { DeclaredAmountPerUnit=.0000000000000000001m }));
        Assert.Throws<ArgumentException>(()=>Build(Enumerable.Repeat(Event(),10001).ToArray()));
        Assert.Throws<ArgumentException>(()=>RacDistributionTimeline.Build([Listing(Equity)],[Event()],Cutoff,TimeSpan.FromDays(366)));
        var result=Build(Event(state:RacDistributionState.Canceled,amount:null) with { RecordDate=null,PaymentDate=null });
        Assert.Empty(result.Events);
    }
}
