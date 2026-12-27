using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

public enum RacDistributionKind { Dividend=1, InterestOnCapital=2, FundIncome=3 }
public enum RacDistributionState { Estimated=1, Announced=2, Canceled=3 }

// Declared event metadata, not an authenticated announcement, entitlement or ledger movement.
public sealed record RacDistributionRevision(RacInstrumentIdentity Identity,long InstrumentVersion,string EventId,
    long Revision,string SourceId,string SourceSha256,RacDistributionKind Kind,RacDistributionState State,
    decimal? DeclaredAmountPerUnit,DateOnly? RecordDate,DateOnly? PaymentDate,
    DateTimeOffset ObservedUtc,DateTimeOffset AvailableUtc);

public sealed record RacDistributionTimelineSnapshot(DateTimeOffset AsOfUtc,TimeSpan MaxEvidenceAge,
    string CatalogSha256,IReadOnlyList<RacDistributionRevision> Events,IReadOnlyList<string> Findings,string EvidenceSha256)
{
    public bool ListingVerified=>false;
    public bool SourceVerified=>false;
    public bool EntitlementVerified=>false;
    public bool ReceiptVerified=>false;
    public bool SustainabilityVerified=>false;
    public bool TradingAuthorized=>false;
}

/// <summary>
/// Offline point-in-time declaration monitor (11.28/09). It never creates a
/// financial movement, derives ownership, computes an entitlement or forecasts
/// income. Data availability is caller-declared, not verified source custody.
/// </summary>
public static class RacDistributionTimeline
{
    private const int MaxRows=10000;
    private const decimal MaxAmountPerUnit=1_000_000_000_000m;

    public static RacDistributionTimelineSnapshot Build(IReadOnlyList<RacInstrumentRevision> instruments,
        IReadOnlyList<RacDistributionRevision> revisions,DateTimeOffset asOf,TimeSpan maxEvidenceAge)
    {
        ArgumentNullException.ThrowIfNull(instruments);
        ArgumentNullException.ThrowIfNull(revisions);
        if(asOf==default||revisions.Count>MaxRows||maxEvidenceAge<=TimeSpan.Zero||
            maxEvidenceAge>TimeSpan.FromDays(365)||revisions.Any(x=>x is null))
            throw new ArgumentException("Invalid distribution timeline boundary.");
        asOf=asOf.ToUniversalTime();
        // Rebuild the existing bounded point-in-time catalogue rather than
        // trusting a caller-constructed snapshot or expanding the universe.
        var catalog=RacInstrumentCatalog.Build(instruments,asOf,maxEvidenceAge);
        var known=revisions.Where(x=>x.AvailableUtc<=asOf).Select(x=>x with
        {
            ObservedUtc=x.ObservedUtc.ToUniversalTime(),AvailableUtc=x.AvailableUtc.ToUniversalTime()
        }).ToArray();
        foreach(var row in known)Validate(row);

        var canonical=known.Distinct().OrderBy(x=>x.Identity.Market,StringComparer.Ordinal)
            .ThenBy(x=>x.Identity.Symbol,StringComparer.Ordinal).ThenBy(x=>x.EventId,StringComparer.Ordinal)
            .ThenBy(x=>x.Revision).ThenBy(x=>x.Identity.AssetClass).ThenBy(x=>x.Identity.QuoteCurrency,StringComparer.Ordinal)
            .ThenBy(x=>x.InstrumentVersion).ThenBy(x=>x.SourceId,StringComparer.Ordinal)
            .ThenBy(x=>x.SourceSha256,StringComparer.Ordinal).ThenBy(x=>x.Kind).ThenBy(x=>x.State)
            .ThenBy(x=>x.DeclaredAmountPerUnit).ThenBy(x=>x.RecordDate).ThenBy(x=>x.PaymentDate)
            .ThenBy(x=>x.ObservedUtc).ThenBy(x=>x.AvailableUtc).ToArray();
        var events=new List<RacDistributionRevision>();
        var findings=new SortedSet<string>(StringComparer.Ordinal);
        foreach(var group in canonical.GroupBy(x=>(x.Identity.Market,x.Identity.Symbol,x.EventId)))
        {
            var key=group.Key.Market+":"+group.Key.Symbol+":"+group.Key.EventId;
            var chain=group.ToArray();
            if(chain.GroupBy(x=>x.Revision).Any(g=>g.Count()!=1))
            {
                findings.Add("CONFLICTING_REVISION:"+key);
                continue;
            }
            var first=chain[0];
            if(first.Revision!=1||first.State==RacDistributionState.Canceled||
                chain.Skip(1).Select((current,index)=>(current,previous:chain[index])).Any(pair=>
                    pair.current.Revision!=pair.previous.Revision+1||
                    pair.current.ObservedUtc<pair.previous.ObservedUtc||pair.current.AvailableUtc<pair.previous.AvailableUtc||
                    pair.current.Identity!=first.Identity||pair.current.InstrumentVersion!=first.InstrumentVersion||
                    pair.current.SourceId!=first.SourceId||pair.current.Kind!=first.Kind||
                    pair.previous.State==RacDistributionState.Canceled||
                    pair.previous.State==RacDistributionState.Announced&&pair.current.State==RacDistributionState.Estimated))
            {
                findings.Add("INVALID_REVISION_CHAIN:"+key);
                continue;
            }
            var latest=chain[^1];
            // No ticker-only lookup, prior revision fallback or assumed listing.
            var listing=catalog.Resolve(latest.Identity);
            if(listing is null||listing.Revision.Version!=latest.InstrumentVersion)
            {
                findings.Add("UNRESOLVED_INSTRUMENT:"+key);
                continue;
            }
            if(asOf-latest.ObservedUtc>maxEvidenceAge)
            {
                findings.Add("STALE_EVIDENCE:"+key);
                continue;
            }
            events.Add(latest);
        }
        if(events.Count==0)findings.Add("NO_CURRENT_DECLARATIONS");
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_DISTRIBUTION_TIMELINE_V1",AsOfUtc=asOf,MaxEvidenceAgeTicks=maxEvidenceAge.Ticks,
            CatalogSha256=catalog.EvidenceSha256,KnownRevisions=canonical.Select(x=>new
            {
                x.Identity.Market,x.Identity.Symbol,AssetClass=x.Identity.AssetClass.ToString(),x.Identity.QuoteCurrency,
                x.InstrumentVersion,x.EventId,x.Revision,x.SourceId,x.SourceSha256,Kind=x.Kind.ToString(),State=x.State.ToString(),
                Amount=x.DeclaredAmountPerUnit?.ToString("G29",CultureInfo.InvariantCulture),x.RecordDate,x.PaymentDate,
                x.ObservedUtc,x.AvailableUtc
            })
        })));
        return new(asOf,maxEvidenceAge,catalog.EvidenceSha256,events.AsReadOnly(),Array.AsReadOnly(findings.ToArray()),digest);
    }

    private static void Validate(RacDistributionRevision row)
    {
        var id=row.Identity;
        if(id is null||id.Market!="B3"||id.QuoteCurrency!="BRL"||id.BaseAsset is not null||
            id.Symbol is not {Length:>=2 and <=32}||!id.Symbol.All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9')||
            id.AssetClass is not (RacAssetClass.Equity or RacAssetClass.RealEstateFund)||
            !Enum.IsDefined(row.Kind)||!Enum.IsDefined(row.State)||
            (id.AssetClass==RacAssetClass.RealEstateFund)!=(row.Kind==RacDistributionKind.FundIncome)||
            row.InstrumentVersion<=0||row.Revision<=0||!ValidToken(row.EventId)||!ValidToken(row.SourceId)||
            row.SourceSha256 is not {Length:64}||row.SourceSha256.Any(c=>!(c is >= '0' and <= '9' or >= 'A' and <= 'F'))||
            row.ObservedUtc==default||row.AvailableUtc==default||row.ObservedUtc>row.AvailableUtc||
            row.DeclaredAmountPerUnit is <=0 or >MaxAmountPerUnit||
            row.DeclaredAmountPerUnit is { } amount&&decimal.Round(amount,18)!=amount||
            row.RecordDate==DateOnly.MinValue||row.PaymentDate==DateOnly.MinValue||
            row.RecordDate is { } record&&row.PaymentDate is { } payment&&payment<record||
            row.State==RacDistributionState.Announced&&row.DeclaredAmountPerUnit is null||
            row.State==RacDistributionState.Canceled&&(row.DeclaredAmountPerUnit is not null||row.RecordDate is not null||row.PaymentDate is not null))
            throw new ArgumentException("Invalid declared distribution metadata.");
    }

    private static bool ValidToken(string? value)=>value is {Length:>0 and <=80}&&
        value.All(c=>c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-');
}
