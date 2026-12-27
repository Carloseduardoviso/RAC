using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

public enum RacFixedIncomeFamily
{
    Treasury=1, Cdb=2, Lci=3, Lca=4, Fund=5
}

// Labels supplied by a source, not inferred rates, yields, or tax treatment.
public enum RacFixedIncomeIndexer
{
    Prefixado=1, PosFixado=2, Hibrido=3
}

public sealed record RacFixedIncomeMetadataIdentity(string IssuerId,string ProductId,
    RacFixedIncomeFamily Family,string Currency);

public sealed record RacFixedIncomeMetadataRevision(RacFixedIncomeMetadataIdentity Identity,long Version,
    string SourceId,string SourceSha256,DateTimeOffset ObservedUtc,DateTimeOffset AvailableUtc,
    DateTimeOffset EffectiveFromUtc,DateTimeOffset? EffectiveUntilUtc,DateOnly? MaturityDate,
    bool OpenEndedDeclared,RacFixedIncomeIndexer? Indexer,string? LiquidityTermsSha256,
    string? CostTermsSha256,string? TaxTermsSha256);

public sealed record RacFixedIncomeMetadataInstrument(RacFixedIncomeMetadataRevision Revision,bool MetadataComplete)
{
    public bool OperationallyVerified=>false;
    public bool TradingAuthorized=>false;
}

public sealed class RacFixedIncomeMetadataSnapshot
{
    private readonly Dictionary<RacFixedIncomeMetadataIdentity,RacFixedIncomeMetadataInstrument> _instruments;

    internal RacFixedIncomeMetadataSnapshot(DateTimeOffset asOfUtc,TimeSpan maxEvidenceAge,
        IReadOnlyList<RacFixedIncomeMetadataInstrument> instruments,IReadOnlyList<string> findings,string digest)
    {
        AsOfUtc=asOfUtc;
        MaxEvidenceAge=maxEvidenceAge;
        Instruments=Array.AsReadOnly(instruments.ToArray());
        Findings=Array.AsReadOnly(findings.ToArray());
        EvidenceSha256=digest;
        _instruments=Instruments.ToDictionary(x=>x.Revision.Identity);
    }

    public DateTimeOffset AsOfUtc {get;}
    public TimeSpan MaxEvidenceAge {get;}
    public IReadOnlyList<RacFixedIncomeMetadataInstrument> Instruments {get;}
    public IReadOnlyList<string> Findings {get;}
    public string EvidenceSha256 {get;}
    public bool OperationallyVerified=>false;
    public bool TradingAuthorized=>false;

    public RacFixedIncomeMetadataInstrument? Resolve(RacFixedIncomeMetadataIdentity identity)
        =>identity is not null&&_instruments.TryGetValue(identity,out var instrument) ? instrument : null;
}

/// <summary>
/// Offline point-in-time catalogue of declared BRL fixed-income metadata.
/// Digests are references to terms, not proof of authenticity or adequacy.
/// No prices, rates, returns, guaranteed terms, valuation, recommendation,
/// executable broker identity or financial authorization.
/// </summary>
public static class RacFixedIncomeMetadataCatalog
{
    private const int MaxRows=10000;

    public static RacFixedIncomeMetadataSnapshot Build(IReadOnlyList<RacFixedIncomeMetadataRevision> revisions,
        DateTimeOffset asOf,TimeSpan maxEvidenceAge)
    {
        ArgumentNullException.ThrowIfNull(revisions);
        if(asOf==default||maxEvidenceAge<=TimeSpan.Zero||maxEvidenceAge>TimeSpan.FromDays(365))
            throw new ArgumentException("Invalid fixed income metadata boundary.");

        asOf=asOf.ToUniversalTime();
        var input=Snapshot(revisions);
        // A future unavailable declaration cannot invalidate or change history.
        var known=input.Where(x=>x.AvailableUtc<=asOf).Select(x=>x with
        {
            ObservedUtc=x.ObservedUtc.ToUniversalTime(),
            AvailableUtc=x.AvailableUtc.ToUniversalTime(),
            EffectiveFromUtc=x.EffectiveFromUtc.ToUniversalTime(),
            EffectiveUntilUtc=x.EffectiveUntilUtc?.ToUniversalTime()
        }).ToArray();
        foreach(var row in known) Validate(row);

        var canonical=known.Distinct()
            .OrderBy(x=>x.Identity.IssuerId,StringComparer.Ordinal)
            .ThenBy(x=>x.Identity.ProductId,StringComparer.Ordinal).ThenBy(x=>x.Version)
            .ThenBy(x=>x.Identity.Family).ThenBy(x=>x.Identity.Currency,StringComparer.Ordinal)
            .ThenBy(x=>x.SourceId,StringComparer.Ordinal).ThenBy(x=>x.SourceSha256,StringComparer.Ordinal)
            .ThenBy(x=>x.ObservedUtc).ThenBy(x=>x.AvailableUtc).ThenBy(x=>x.EffectiveFromUtc)
            .ThenBy(x=>x.EffectiveUntilUtc).ThenBy(x=>x.MaturityDate).ThenBy(x=>x.OpenEndedDeclared)
            .ThenBy(x=>x.Indexer).ThenBy(x=>x.LiquidityTermsSha256,StringComparer.Ordinal)
            .ThenBy(x=>x.CostTermsSha256,StringComparer.Ordinal).ThenBy(x=>x.TaxTermsSha256,StringComparer.Ordinal)
            .ToArray();

        var findings=new SortedSet<string>(StringComparer.Ordinal);
        var instruments=new List<RacFixedIncomeMetadataInstrument>();
        foreach(var listing in canonical.GroupBy(x=>(x.Identity.IssuerId,x.Identity.ProductId)))
        {
            var key=listing.Key.IssuerId+":"+listing.Key.ProductId;
            if(listing.GroupBy(x=>x.Version).Any(g=>g.Count()!=1))
            {
                findings.Add("CONFLICTING_VERSION:"+key);
                continue;
            }
            if(listing.Select(x=>x.Identity).Distinct().Count()!=1)
            {
                findings.Add("CONFLICTING_IDENTITY:"+key);
                continue;
            }
            var applicable=listing.Where(x=>x.EffectiveFromUtc<=asOf&&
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

            bool complete=(row.MaturityDate.HasValue||row.OpenEndedDeclared)&&row.Indexer.HasValue&&
                row.LiquidityTermsSha256 is not null&&row.CostTermsSha256 is not null&&row.TaxTermsSha256 is not null;
            if(!complete)findings.Add("INCOMPLETE_METADATA:"+key);
            instruments.Add(new(row,complete));
        }
        if(instruments.Count==0)findings.Add("NO_EFFECTIVE_INSTRUMENTS");
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_FIXED_INCOME_METADATA_V1",AsOfUtc=asOf,MaxEvidenceAgeTicks=maxEvidenceAge.Ticks,
            KnownRevisions=canonical
        })));
        return new(asOf,maxEvidenceAge,instruments,findings.ToArray(),digest);
    }

    private static RacFixedIncomeMetadataRevision[] Snapshot(IReadOnlyList<RacFixedIncomeMetadataRevision> input)
    {
        try
        {
            int count=input.Count;
            if(count is <0 or >MaxRows)throw new ArgumentException("Invalid fixed income metadata boundary.");
            var rows=new List<RacFixedIncomeMetadataRevision>(count);
            foreach(var row in input)
            {
                if(rows.Count==count||row is null)throw new ArgumentException("Invalid fixed income metadata boundary.");
                rows.Add(row);
            }
            if(rows.Count!=count||input.Count!=count)
                throw new ArgumentException("Invalid fixed income metadata boundary.");
            return rows.ToArray();
        }
        catch(InvalidOperationException)
        {
            throw new ArgumentException("Invalid fixed income metadata boundary.");
        }
    }

    private static void Validate(RacFixedIncomeMetadataRevision row)
    {
        var id=row.Identity;
        if(id is null||!ValidId(id.IssuerId)||!ValidId(id.ProductId)||!Enum.IsDefined(id.Family)||id.Currency!="BRL"||
            row.Version<=0||!ValidId(row.SourceId)||!ValidDigest(row.SourceSha256)||
            row.ObservedUtc==default||row.AvailableUtc==default||row.EffectiveFromUtc==default||
            row.ObservedUtc>row.AvailableUtc||row.EffectiveUntilUtc<=row.EffectiveFromUtc||
            row.MaturityDate==DateOnly.MinValue||
            row.OpenEndedDeclared&&(id.Family!=RacFixedIncomeFamily.Fund||row.MaturityDate.HasValue)||
            row.Indexer.HasValue&&!Enum.IsDefined(row.Indexer.Value)||
            row.LiquidityTermsSha256 is not null&&!ValidDigest(row.LiquidityTermsSha256)||
            row.CostTermsSha256 is not null&&!ValidDigest(row.CostTermsSha256)||
            row.TaxTermsSha256 is not null&&!ValidDigest(row.TaxTermsSha256))
            throw new ArgumentException("Invalid declared fixed income metadata.");
    }

    private static bool ValidId(string? value)=>value is {Length:>0 and <=80}&&
        value[0] is >= 'a' and <= 'z'&&value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');

    private static bool ValidDigest(string? value)=>value is {Length:64}&&
        value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
}
