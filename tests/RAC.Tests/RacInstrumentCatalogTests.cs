using RAC.Application;

namespace RAC.Tests;

public sealed class RacInstrumentCatalogTests
{
    private static readonly DateTimeOffset AsOf=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static readonly string Proof=new('A',64);
    private static readonly RacInstrumentIdentity Crypto=new("BINANCE_SPOT","BTCUSDT",RacAssetClass.CryptoSpot,"USDT","BTC");
    private static readonly RacInstrumentIdentity Equity=new("B3","TEST3",RacAssetClass.Equity,"BRL",null);
    private static readonly RacInstrumentIdentity Fii=new("B3","TEST11",RacAssetClass.RealEstateFund,"BRL",null);

    private static RacInstrumentRevision Revision(RacInstrumentIdentity identity,long version=1) =>
        new(identity,version,"fixture_source",Proof,AsOf.AddDays(-2),AsOf.AddDays(-1),
            AsOf.AddDays(-10),null,"fixture_calendar",2,4,.01m,.0001m,2);
    private static RacInstrumentCatalogSnapshot Build(params RacInstrumentRevision[] revisions) =>
        RacInstrumentCatalog.Build(revisions,AsOf,TimeSpan.FromDays(30));

    [Fact]
    public void DistinctMarketsAndClassesDoNotShareInstrumentIdentityOrPermissions()
    {
        // Fictional listing collision: no assertion that this ticker exists on B3.
        var sameTicker=Equity with {Symbol="BTCUSDT"};
        var snapshot=Build(Revision(Crypto),Revision(sameTicker),Revision(Fii));
        Assert.Equal(3,snapshot.Instruments.Count);
        var crypto=snapshot.Resolve(Crypto)!;
        var equity=snapshot.Resolve(sameTicker)!;
        Assert.NotEqual(crypto.Revision.Identity,equity.Revision.Identity);
        Assert.True(crypto.LegacyCryptoReferenceCompatible);
        Assert.False(equity.LegacyCryptoReferenceCompatible);
        Assert.True(crypto.MetadataComplete);
        Assert.True(equity.InitialScope);
        Assert.Equal("BRL",equity.Revision.Identity.QuoteCurrency);
        Assert.Equal(.01m,equity.Revision.PriceTick);
        Assert.Equal(.0001m,equity.Revision.QuantityLot);
        Assert.Equal(2,equity.Revision.SettlementBusinessDays);
        Assert.Equal("fixture_calendar",equity.Revision.CalendarId);
        Assert.All(snapshot.Instruments,x=>{Assert.False(x.TradingAuthorized);Assert.False(x.OperationallyVerified);});
        Assert.False(snapshot.TradingAuthorized);
    }

    [Fact]
    public void SameListingWithOverlappingClassOrVersionCannotBeSelected()
    {
        var collision=Equity with {AssetClass=RacAssetClass.RealEstateFund};
        var snapshot=Build(Revision(Equity),Revision(collision,2));
        Assert.Empty(snapshot.Instruments);
        Assert.Contains("AMBIGUOUS_EFFECTIVE_REVISION:B3:TEST3",snapshot.Findings);
        var conflicting=Build(Revision(Equity),Revision(Equity) with {PriceTick=.02m});
        Assert.Empty(conflicting.Instruments);
        Assert.Contains("CONFLICTING_VERSION:B3:TEST3",conflicting.Findings);
    }

    [Fact]
    public void EffectiveWindowIsHalfOpenAndHistoricalRevisionRemainsReproducible()
    {
        var old=Revision(Equity) with {EffectiveUntilUtc=AsOf};
        var next=Revision(Equity,2) with {EffectiveFromUtc=AsOf,PriceTick=.02m};
        var earlier=RacInstrumentCatalog.Build([old,next],AsOf.AddSeconds(-1),TimeSpan.FromDays(30));
        Assert.Equal(1,earlier.Resolve(Equity)!.Revision.Version);
        var live=Build(old,next);
        Assert.Equal(2,live.Resolve(Equity)!.Revision.Version);
        Assert.Equal(.02m,live.Resolve(Equity)!.Revision.PriceTick);
    }

    [Fact]
    public void FutureAvailableRevisionIsInvisibleToPastCatalogAndDigest()
    {
        var original=Revision(Equity);
        var unknown=original with {Version=2,AvailableUtc=AsOf.AddSeconds(1),PriceTick=.03m};
        var current=Build(original);
        var withFuture=Build(original,unknown);
        Assert.Equal(current.EvidenceSha256,withFuture.EvidenceSha256);
        Assert.Equal(current.Resolve(Equity)!.Revision,withFuture.Resolve(Equity)!.Revision);
        Assert.DoesNotContain(withFuture.Instruments,x=>x.Revision.Version==2);
    }

    [Fact]
    public void StaleOrIncompleteMetadataCannotMasqueradeAsVerifiedTradability()
    {
        var stale=Revision(Equity) with {ObservedUtc=AsOf.AddDays(-40)};
        var partial=Revision(Fii) with {CalendarId=null,SettlementBusinessDays=null,PriceTick=null};
        var snapshot=Build(stale,partial);
        Assert.Null(snapshot.Resolve(Equity));
        Assert.Contains("STALE_METADATA:B3:TEST3",snapshot.Findings);
        var row=snapshot.Resolve(Fii)!;
        Assert.False(row.MetadataComplete);
        Assert.Null(row.Revision.CalendarId);
        Assert.Null(row.Revision.PriceTick);
        Assert.Null(row.Revision.SettlementBusinessDays);
        Assert.Contains("INCOMPLETE_METADATA:B3:TEST11",snapshot.Findings);
        Assert.False(row.TradingAuthorized);
    }

    [Fact]
    public void IdenticalEvidenceDuplicatesAreIdempotentAndMetadataChangesAlterDigest()
    {
        var a=Revision(Crypto);
        var b=Revision(Equity);
        var snapshot=Build(a,b);
        var reordered=Build(b,a,a with {ObservedUtc=a.ObservedUtc.ToOffset(TimeSpan.FromHours(-4)),PriceTick=.010m});
        Assert.Equal(snapshot.EvidenceSha256,reordered.EvidenceSha256);
        Assert.Equal(2,reordered.Instruments.Count);
        Assert.NotEqual(snapshot.EvidenceSha256,Build(a,b with {QuantityLot=.0002m}).EvidenceSha256);
    }

    [Fact]
    public void ExpandedClassesRemainDeclaredOnlyAndCannotAlterLegacyCryptoUniverse()
    {
        var etf=Equity with {Symbol="FUND11",AssetClass=RacAssetClass.ExchangeTradedFund};
        var unmonitored=Crypto with {Symbol="NEWUSDT",BaseAsset="NEW"};
        var snapshot=Build(Revision(etf),Revision(unmonitored));
        Assert.False(snapshot.Resolve(etf)!.InitialScope);
        Assert.False(snapshot.Resolve(etf)!.TradingAuthorized);
        Assert.False(snapshot.Resolve(unmonitored)!.LegacyCryptoReferenceCompatible);
        Assert.False(snapshot.Resolve(unmonitored)!.TradingAuthorized);
    }

    [Fact]
    public void RejectsMalformedIdentityPrecisionSettlementAndTemporalSource()
    {
        Assert.Throws<ArgumentException>(()=>Build(Revision(Equity with {QuoteCurrency="USD"})));
        Assert.Throws<ArgumentException>(()=>Build(Revision(Crypto with {Symbol="BTCBRL"})));
        Assert.Throws<ArgumentException>(()=>Build(Revision(Equity with {Market="BINANCE_SPOT"})));
        Assert.Throws<ArgumentException>(()=>Build(Revision(Equity with {AssetClass=(RacAssetClass)999})));
        Assert.Throws<ArgumentException>(()=>Build(Revision(Equity) with {PriceTick=.001m,PricePrecision=2}));
        Assert.Throws<ArgumentException>(()=>Build(Revision(Equity) with {QuantityLot=0}));
        Assert.Throws<ArgumentException>(()=>Build(Revision(Equity) with {SettlementBusinessDays=-1}));
        Assert.Throws<ArgumentException>(()=>Build(Revision(Equity) with {AvailableUtc=AsOf.AddDays(-3)}));
        Assert.Throws<ArgumentException>(()=>Build(Revision(Equity) with {EffectiveUntilUtc=AsOf.AddDays(-11)}));
        Assert.Throws<ArgumentException>(()=>Build(Revision(Equity) with {SourceEvidenceSha256="unknown"}));
    }
}
