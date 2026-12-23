using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Declared movement of abstract mass across two fictional snapshots.
/// Not transactions, target allocation, risk estimates, return or recommendations.</summary>
public static class RacSyntheticRotationDiagnostics
{
    public sealed record Protocol(DateTimeOffset DeclaredUtc,DateTimeOffset PreviousUtc,DateTimeOffset CurrentUtc,
        TimeSpan MaxEvidenceAge,decimal NormalCostRate,decimal StressCostRate,decimal MaxTurnover,
        decimal MaxGroupShare,IReadOnlyList<RacInstrumentIdentity> Roster);
    public sealed record Observation(RacInstrumentIdentity Identity,string Sector,DateTimeOffset SnapshotUtc,
        DateTimeOffset ObservedUtc,DateTimeOffset AvailableUtc,decimal Mass,string EvidenceSha256);
    public sealed record GroupRow(string Axis,string Group,decimal PreviousShare,decimal CurrentShare,decimal Delta);
    public sealed record Report(string Status,int ExpectedMembers,bool Abstain,decimal? OneWayTurnover,
        decimal? GrossMovement,decimal? NormalCostBurden,decimal? StressCostBurden,decimal? MaximumCurrentGroupShare,
        IReadOnlyList<GroupRow> Groups,IReadOnlyList<string> Findings,string EvidenceSha256)
    {
        public bool AllocationAuthorized=>false;
        public bool RecommendationProvided=>false;
        public bool RiskChangeAuthorized=>false;
        public bool TradingAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool IndependentEvidenceAuthenticated=>false;
    }

    public static Report Assess(Protocol protocol,IReadOnlyList<RacInstrumentRevision> catalogRevisions,
        IReadOnlyList<Observation> observations)
    {
        var p=Canonical(protocol);
        ArgumentNullException.ThrowIfNull(catalogRevisions);
        ArgumentNullException.ThrowIfNull(observations);
        if(catalogRevisions.Count>10000||observations.Count>1000||observations.Any(x=>x is null)||
            catalogRevisions.Any(x=>x is null))
            throw new ArgumentException("Invalid bounded synthetic snapshot inputs.");
        var roster=p.Roster.ToHashSet();
        var listingKeys=roster.Select(x=>(x.Market,x.Symbol)).ToHashSet();
        if(catalogRevisions.Any(x=>x.Identity is null&&x.AvailableUtc<=p.CurrentUtc))
            throw new ArgumentException("Invalid known catalogue identity.");
        // Preserve conflicting class evidence for the same listing key.
        var catalogRows=catalogRevisions.Where(x=>x.Identity is not null&&
            listingKeys.Contains((x.Identity.Market,x.Identity.Symbol))).ToArray();
        var before=RacInstrumentCatalog.Build(catalogRows,p.PreviousUtc,p.MaxEvidenceAge);
        var after=RacInstrumentCatalog.Build(catalogRows,p.CurrentUtc,p.MaxEvidenceAge);
        var findings=new SortedSet<string>(StringComparer.Ordinal);
        var known=new List<Observation>();
        foreach(var x in observations)
        {
            if(x.AvailableUtc>p.CurrentUtc)continue;
            if(x.SnapshotUtc!=p.PreviousUtc&&x.SnapshotUtc!=p.CurrentUtc)
                throw new ArgumentException("Unexpected snapshot time.");
            if(x.AvailableUtc>x.SnapshotUtc)continue; // Crucially, cutoff is the snapshot, not later comparison.
            if(!roster.Contains(x.Identity)||!Sector(x.Sector)||x.ObservedUtc==default||
                x.ObservedUtc>x.AvailableUtc||x.Mass is <0m or >1m||!Digest(x.EvidenceSha256))
                throw new ArgumentException("Malformed known synthetic observation.");
            if(x.SnapshotUtc-x.ObservedUtc>p.MaxEvidenceAge)findings.Add("SNAPSHOT_STALE");
            known.Add(x with {SnapshotUtc=x.SnapshotUtc.ToUniversalTime(),ObservedUtc=x.ObservedUtc.ToUniversalTime(),
                AvailableUtc=x.AvailableUtc.ToUniversalTime()});
        }
        var canonicalObservations=known.Select(x=>JsonSerializer.Serialize(new {x.Identity,x.Sector,x.SnapshotUtc,
                x.ObservedUtc,x.AvailableUtc,Mass=Number(x.Mass),x.EvidenceSha256}))
            .Order(StringComparer.Ordinal).ToArray();

        Report Finish(string status,decimal? gross=null,decimal? maximum=null,GroupRow[]? groups=null)
        {
            groups??=[];
            decimal? turnover=gross/2m,normal=gross*p.NormalCostRate,stress=gross*p.StressCostRate;
            var evidence=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_SYNTHETIC_ROTATION_DIAGNOSTIC_V1",p.DeclaredUtc,p.PreviousUtc,p.CurrentUtc,
                MaxEvidenceAgeTicks=p.MaxEvidenceAge.Ticks,NormalCostRate=Number(p.NormalCostRate),
                StressCostRate=Number(p.StressCostRate),MaxTurnover=Number(p.MaxTurnover),MaxGroupShare=Number(p.MaxGroupShare),
                p.Roster,PreviousCatalog=before.EvidenceSha256,CurrentCatalog=after.EvidenceSha256,
                Observations=canonicalObservations,Status=status,Turnover=Number(turnover),Gross=Number(gross),
                Normal=Number(normal),Stress=Number(stress),Maximum=Number(maximum),Findings=findings.ToArray(),
                Groups=groups.Select(g=>new {g.Axis,g.Group,Previous=Number(g.PreviousShare),Current=Number(g.CurrentShare),Delta=Number(g.Delta)})
            })));
            return new(status,p.Roster.Count,findings.Count>0,turnover,gross,normal,stress,maximum,
                Array.AsReadOnly(groups),Array.AsReadOnly(findings.ToArray()),evidence);
        }

        if(p.Roster.Any(id=>before.Resolve(id)?.MetadataComplete!=true||after.Resolve(id)?.MetadataComplete!=true))
            findings.Add("CATALOG_INCOMPLETE");
        if(known.GroupBy(x=>(x.Identity,x.SnapshotUtc)).Any(g=>g.Count()!=1)||
            known.Select(x=>x.EvidenceSha256).Distinct(StringComparer.Ordinal).Count()!=known.Count)
            findings.Add("SNAPSHOT_AMBIGUOUS");
        if(known.Select(x=>(x.Identity,x.SnapshotUtc)).Distinct().Count()!=p.Roster.Count*2)
            findings.Add("SNAPSHOT_INCOMPLETE");
        if(findings.Count>0)return Finish("INCOMPLETE_MOVEMENT_ABSTAIN");

        var previous=known.Where(x=>x.SnapshotUtc==p.PreviousUtc).ToDictionary(x=>x.Identity);
        var current=known.Where(x=>x.SnapshotUtc==p.CurrentUtc).ToDictionary(x=>x.Identity);
        if(previous.Values.Sum(x=>x.Mass)!=1m||current.Values.Sum(x=>x.Mass)!=1m)
            findings.Add("MASS_NOT_CONSERVED");
        if(p.Roster.Any(id=>previous[id].Sector!=current[id].Sector))
            findings.Add("TAXONOMY_CHANGED");
        if(findings.Count>0)return Finish("INCOMPLETE_MOVEMENT_ABSTAIN");

        GroupRow[] Axis(string axis,Func<RacInstrumentIdentity,string> key)=>
            p.Roster.GroupBy(key,StringComparer.Ordinal).OrderBy(g=>g.Key,StringComparer.Ordinal)
                .Select(g=>
                {
                    var old=g.Sum(id=>previous[id].Mass);
                    var now=g.Sum(id=>current[id].Mass);
                    return new GroupRow(axis,g.Key,old,now,now-old);
                }).ToArray();
        var groups=Axis("CLASS",id=>id.AssetClass.ToString()).Concat(Axis("SECTOR",id=>previous[id].Sector)).ToArray();
        var gross=p.Roster.Sum(id=>Math.Abs(current[id].Mass-previous[id].Mass));
        var maximum=groups.Max(g=>g.CurrentShare);
        if(gross/2m>p.MaxTurnover)findings.Add("TURNOVER_LIMIT_EXCEEDED");
        if(maximum>p.MaxGroupShare)findings.Add("GROUP_SHARE_LIMIT_EXCEEDED");
        return Finish(findings.Count==0?"DECLARED_SYNTHETIC_MOVEMENT_ONLY":"DECLARED_LIMIT_ABSTAIN",gross,maximum,groups);
    }

    private static Protocol Canonical(Protocol p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if(p.DeclaredUtc==default||p.DeclaredUtc>p.PreviousUtc||p.PreviousUtc>=p.CurrentUtc||
            p.CurrentUtc-p.DeclaredUtc>TimeSpan.FromDays(365)||p.MaxEvidenceAge<=TimeSpan.Zero||
            p.MaxEvidenceAge>TimeSpan.FromDays(365)||p.NormalCostRate<0m||p.StressCostRate<p.NormalCostRate||
            p.StressCostRate>.1m||p.MaxTurnover is <=0m or >1m||p.MaxGroupShare is <=0m or >1m||
            p.Roster is null||p.Roster.Count is <2 or >100||p.Roster.Any(id=>!Fictional(id)))
            throw new ArgumentException("Invalid synthetic movement protocol.");
        var roster=p.Roster.OrderBy(x=>x.Symbol,StringComparer.Ordinal).ToArray();
        if(roster.Select(x=>x.Symbol).Distinct(StringComparer.Ordinal).Count()!=roster.Length)
            throw new ArgumentException("Duplicate fictional listing.");
        return p with {DeclaredUtc=p.DeclaredUtc.ToUniversalTime(),PreviousUtc=p.PreviousUtc.ToUniversalTime(),
            CurrentUtc=p.CurrentUtc.ToUniversalTime(),Roster=Array.AsReadOnly(roster)};
    }

    private static bool Fictional(RacInstrumentIdentity? id)=>id is not null&&id.Market=="B3"&&
        id.QuoteCurrency=="BRL"&&id.BaseAsset is null&&Enum.IsDefined(id.AssetClass)&&
        id.AssetClass!=RacAssetClass.CryptoSpot&&id.Symbol is {Length:>=6 and <=32}&&
        id.Symbol.StartsWith("SYNTH",StringComparison.Ordinal)&&id.Symbol.All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9');
    private static bool Sector(string? value)=>value is {Length:8}&&value.StartsWith("SECTOR_",StringComparison.Ordinal)&&
        value[7] is >= 'A' and <= 'Z';
    private static bool Digest(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string? Number(decimal? value)=>value?.ToString("G29",CultureInfo.InvariantCulture);
}
