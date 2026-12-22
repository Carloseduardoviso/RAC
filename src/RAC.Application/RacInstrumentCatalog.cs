using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using RAC.Domain;

namespace RAC.Application;

public enum RacAssetClass
{
    CryptoSpot=1, Equity=2, RealEstateFund=3, ExchangeTradedFund=4,
    DepositaryReceipt=5, AgriculturalFund=6, InfrastructureFund=7
}

// Caller-declared listing identity; class/quote are explicit, not inferred
// from a ticker suffix. No account, credential, executable quote or order.
public sealed record RacInstrumentIdentity(string Market,string Symbol,RacAssetClass AssetClass,
    string QuoteCurrency,string? BaseAsset);

public sealed record RacInstrumentRevision(RacInstrumentIdentity Identity,long Version,string SourceId,
    string SourceEvidenceSha256,DateTimeOffset ObservedUtc,DateTimeOffset AvailableUtc,
    DateTimeOffset EffectiveFromUtc,DateTimeOffset? EffectiveUntilUtc,string? CalendarId,
    int? PricePrecision,int? QuantityPrecision,decimal? PriceTick,decimal? QuantityLot,int? SettlementBusinessDays);

public sealed record RacCatalogInstrument(RacInstrumentRevision Revision,bool MetadataComplete,bool InitialScope,
    bool LegacyCryptoReferenceCompatible)
{
    public bool OperationallyVerified => false;
    public bool TradingAuthorized => false;
}

public sealed record RacInstrumentCatalogSnapshot(DateTimeOffset AsOfUtc,TimeSpan MaxEvidenceAge,
    IReadOnlyList<RacCatalogInstrument> Instruments,IReadOnlyList<string> Findings,string EvidenceSha256)
{
    public bool TradingAuthorized => false;
    // No ticker-only lookup or silent cross-market / cross-currency fallback.
    public RacCatalogInstrument? Resolve(RacInstrumentIdentity identity)
        => Instruments.SingleOrDefault(x=>x.Revision.Identity==identity);
}

/// <summary>
/// Point-in-time metadata catalogue for isolated planning. The registered
/// legacy market universe, adapters, settlement engine, trading calendars
/// and authorization policies remain unchanged.
/// </summary>
public static class RacInstrumentCatalog
{
    private const int MaxRows=10000;
    private const decimal MaxIncrement=1_000_000_000_000m;

    public static RacInstrumentCatalogSnapshot Build(IReadOnlyList<RacInstrumentRevision> revisions,
        DateTimeOffset asOf,TimeSpan maxEvidenceAge)
    {
        ArgumentNullException.ThrowIfNull(revisions);
        if(revisions.Count>MaxRows||maxEvidenceAge<=TimeSpan.Zero||maxEvidenceAge>TimeSpan.FromDays(365)||
            revisions.Any(x=>x is null))throw new ArgumentException("Invalid instrument catalogue boundary.");
        asOf=asOf.ToUniversalTime();

        // Unavailable evidence cannot affect a historical snapshot: do not
        // expose it, hash it, select it or let it invalidate an earlier listing.
        var known=revisions.Where(x=>x.AvailableUtc<=asOf).Select(x=>x with {
            ObservedUtc=x.ObservedUtc.ToUniversalTime(),AvailableUtc=x.AvailableUtc.ToUniversalTime(),
            EffectiveFromUtc=x.EffectiveFromUtc.ToUniversalTime(),EffectiveUntilUtc=x.EffectiveUntilUtc?.ToUniversalTime()
        }).ToArray();
        foreach(var item in known)Validate(item);

        var canonical=known.Distinct().OrderBy(x=>x.Identity.Market,StringComparer.Ordinal)
            .ThenBy(x=>x.Identity.Symbol,StringComparer.Ordinal).ThenBy(x=>x.Version)
            .ThenBy(x=>x.Identity.AssetClass).ThenBy(x=>x.Identity.QuoteCurrency,StringComparer.Ordinal)
            .ThenBy(x=>x.Identity.BaseAsset,StringComparer.Ordinal).ThenBy(x=>x.SourceId,StringComparer.Ordinal)
            .ThenBy(x=>x.SourceEvidenceSha256,StringComparer.Ordinal).ThenBy(x=>x.ObservedUtc)
            .ThenBy(x=>x.AvailableUtc).ThenBy(x=>x.EffectiveFromUtc).ThenBy(x=>x.EffectiveUntilUtc)
            .ThenBy(x=>x.CalendarId,StringComparer.Ordinal).ThenBy(x=>x.PricePrecision).ThenBy(x=>x.QuantityPrecision)
            .ThenBy(x=>x.PriceTick).ThenBy(x=>x.QuantityLot).ThenBy(x=>x.SettlementBusinessDays).ToArray();

        var findings=new SortedSet<string>(StringComparer.Ordinal);
        var rows=new List<RacCatalogInstrument>();
        foreach(var listing in canonical.GroupBy(x=>(x.Identity.Market,x.Identity.Symbol)))
        {
            var key=listing.Key.Market+":"+listing.Key.Symbol;
            // A revision is immutable across the listing, even if conflicting
            // definitions purport to apply at different points in history.
            if(listing.GroupBy(x=>x.Version).Any(g=>g.Count()!=1))
            {
                findings.Add("CONFLICTING_VERSION:"+key);
                continue;
            }
            var applicable=listing.Where(x=>x.EffectiveFromUtc<=asOf &&
                (x.EffectiveUntilUtc is null||asOf<x.EffectiveUntilUtc)).ToArray();
            if(applicable.Length==0)continue;
            if(applicable.Length!=1)
            {
                findings.Add("AMBIGUOUS_EFFECTIVE_REVISION:"+key);
                continue;
            }
            var row=applicable[0];
            if(asOf-row.ObservedUtc>maxEvidenceAge)
            {
                findings.Add("STALE_METADATA:"+key);
                continue;
            }
            var complete=row.CalendarId is not null&&row.PricePrecision.HasValue&&row.QuantityPrecision.HasValue&&
                row.PriceTick.HasValue&&row.QuantityLot.HasValue&&row.SettlementBusinessDays.HasValue;
            if(!complete)findings.Add("INCOMPLETE_METADATA:"+key);
            var initial=row.Identity.AssetClass is RacAssetClass.CryptoSpot or RacAssetClass.Equity or RacAssetClass.RealEstateFund;
            var legacy=row.Identity.Market=="BINANCE_SPOT"&&row.Identity.AssetClass==RacAssetClass.CryptoSpot&&
                row.Identity.QuoteCurrency=="USDT"&&RacMarketSymbols.IsSupported(row.Identity.Symbol);
            rows.Add(new(row,complete,initial,legacy));
        }
        if(rows.Count==0)findings.Add("NO_EFFECTIVE_INSTRUMENTS");
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_INSTRUMENT_CATALOG_V1",AsOfUtc=asOf,MaxEvidenceAgeTicks=maxEvidenceAge.Ticks,
            KnownRevisions=canonical.Select(x=>new {x.Identity.Market,x.Identity.Symbol,AssetClass=x.Identity.AssetClass.ToString(),
                x.Identity.QuoteCurrency,x.Identity.BaseAsset,x.Version,x.SourceId,x.SourceEvidenceSha256,
                x.ObservedUtc,x.AvailableUtc,x.EffectiveFromUtc,x.EffectiveUntilUtc,x.CalendarId,x.PricePrecision,
                x.QuantityPrecision,PriceTick=Canonical(x.PriceTick),QuantityLot=Canonical(x.QuantityLot),
                x.SettlementBusinessDays})
        })));
        return new(asOf,maxEvidenceAge,rows.AsReadOnly(),Array.AsReadOnly(findings.ToArray()),digest);
    }

    private static void Validate(RacInstrumentRevision row)
    {
        var id=row.Identity;
        if(id is null||!Enum.IsDefined(id.AssetClass)||!ValidCode(id.Symbol,2,32)||
            id.QuoteCurrency is not {Length:>=3 and <=8}||
            !id.QuoteCurrency.All(c=>c is >= 'A' and <= 'Z'))
            throw new ArgumentException("Invalid instrument identity.");

        // The first scope is Binance Spot and Brazilian listings only. Other
        // asset classes here are descriptive 11.19 extensions, not enabled.
        if(id.AssetClass==RacAssetClass.CryptoSpot)
        {
            if(id.Market!="BINANCE_SPOT"||!ValidCode(id.BaseAsset,2,20)||
                id.BaseAsset==id.QuoteCurrency||id.Symbol!=id.BaseAsset+id.QuoteCurrency)
                throw new ArgumentException("Invalid declared crypto pair identity.");
        }
        else if(id.Market!="B3"||id.QuoteCurrency!="BRL"||id.BaseAsset is not null)
            throw new ArgumentException("Invalid declared Brazilian listing identity.");

        if(row.Version<=0||!ValidIdentifier(row.SourceId)||
            row.SourceEvidenceSha256 is not {Length:64}||
            row.SourceEvidenceSha256.Any(c=>!(c is >= '0' and <= '9' or >= 'A' and <= 'F'))||
            row.ObservedUtc==default||row.AvailableUtc==default||row.EffectiveFromUtc==default||
            row.ObservedUtc>row.AvailableUtc||row.EffectiveUntilUtc<=row.EffectiveFromUtc||
            row.CalendarId is not null&&!ValidIdentifier(row.CalendarId)||
            row.PricePrecision is <0 or >18||row.QuantityPrecision is <0 or >18||
            row.PriceTick is <=0 or >MaxIncrement||row.QuantityLot is <=0 or >MaxIncrement||
            row.SettlementBusinessDays is <0 or >30)
            throw new ArgumentException("Invalid instrument revision metadata.");
        if(row.PriceTick is { } price&&row.PricePrecision is { } precision&&decimal.Round(price,precision)!=price||
            row.QuantityLot is { } lot&&row.QuantityPrecision is { } quantity&&decimal.Round(lot,quantity)!=lot)
            throw new ArgumentException("Tick or lot exceeds declared decimal precision.");
    }

    private static bool ValidCode(string? value,int min,int max)=>value is not null&&value.Length>=min&&
        value.Length<=max&&value.All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9');
    private static bool ValidIdentifier(string? value)=>value is {Length:>0 and <=80}&&
        value.All(c=>c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-');
    private static string? Canonical(decimal? value)=>value?.ToString("G29",CultureInfo.InvariantCulture);
}
