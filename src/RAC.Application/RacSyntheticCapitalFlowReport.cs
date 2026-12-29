using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Descriptive declared fictional regional flow observations.
/// No global sum (regional flows can overlap), currency conversion, predictions or actions.</summary>
public static class RacSyntheticCapitalFlowReport
{
    public sealed record Scope(string Region,string Currency,string SourceId);
    public sealed record Observation(Scope Scope,DateTimeOffset StartUtc,DateTimeOffset EndUtc,
        DateTimeOffset PublishedUtc,DateTimeOffset AvailableUtc,long InflowMinorUnits,long OutflowMinorUnits,
        string Quality,string EvidenceSha256);
    public sealed record Row(Scope Scope,string Status,string? DeclaredQuality,TimeSpan? PublicationLag,
        TimeSpan? AvailabilityLag,long? InflowMinorUnits,long? OutflowMinorUnits,long? NetMinorUnits);
    public sealed record Report(string Status,IReadOnlyList<Row> Rows,string EvidenceSha256)
    {
        public bool SourceVerified=>false;
        public bool TradingAuthorized=>false;
        public bool RecommendationProvided=>false;
        public bool TransferAuthorized=>false;
    }
    public static Report Build(string mode,DateTimeOffset start,DateTimeOffset end,DateTimeOffset asOf,
        TimeSpan maxAvailabilityLag,IReadOnlyList<Scope> expected,IReadOnlyList<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(observations);
        if(mode!="SYNTHETIC_ONLY"||start==default||start>=end||end-start>TimeSpan.FromDays(366)||asOf<end||
            maxAvailabilityLag<=TimeSpan.Zero||maxAvailabilityLag>TimeSpan.FromDays(366)||
            expected.Count is <1 or >100||observations.Count>1000)
            throw new ArgumentException("Invalid fictional capital flow scope.");
        start=start.ToUniversalTime();end=end.ToUniversalTime();asOf=asOf.ToUniversalTime();
        var roster=expected.ToArray();
        if(roster.Any(x=>x is null||!DemoId(x.Region)||!DemoId(x.SourceId)||
            x.Currency is not {Length:3}||x.Currency.Any(c=>c is <'A' or >'Z'))||
            roster.Select(x=>(x.Region,x.Currency)).Distinct().Count()!=roster.Length)
            throw new ArgumentException("Ambiguous fictional region/currency scope.");
        roster=roster.OrderBy(x=>x.Region,StringComparer.Ordinal).ThenBy(x=>x.Currency,StringComparer.Ordinal).ToArray();
        var known=new List<Observation>();
        foreach(var row in observations)
        {
            ArgumentNullException.ThrowIfNull(row);
            if(row.AvailableUtc>asOf)continue;
            if(!roster.Contains(row.Scope)||row.StartUtc!=start||row.EndUtc!=end||
                row.PublishedUtc<end||row.AvailableUtc<row.PublishedUtc||
                row.InflowMinorUnits is <0 or >1_000_000_000_000L||
                row.OutflowMinorUnits is <0 or >1_000_000_000_000L||
                row.Quality is not ("DECLARED_COMPLETE" or "DECLARED_PARTIAL" or "UNKNOWN")||!Digest(row.EvidenceSha256))
                throw new ArgumentException("Invalid known fictional flow declaration.");
            known.Add(row with{StartUtc=start,EndUtc=end,PublishedUtc=row.PublishedUtc.ToUniversalTime(),
                AvailableUtc=row.AvailableUtc.ToUniversalTime()});
        }
        var canonical=known.Distinct().OrderBy(x=>x.Scope.Region,StringComparer.Ordinal)
            .ThenBy(x=>x.Scope.Currency,StringComparer.Ordinal).ThenBy(x=>x.PublishedUtc)
            .ThenBy(x=>x.AvailableUtc).ThenBy(x=>x.Quality,StringComparer.Ordinal)
            .ThenBy(x=>x.InflowMinorUnits).ThenBy(x=>x.OutflowMinorUnits)
            .ThenBy(x=>x.EvidenceSha256,StringComparer.Ordinal).ToArray();
        var rows=new List<Row>();
        foreach(var scope in roster)
        {
            var declarations=canonical.Where(x=>x.Scope==scope).ToArray();
            if(declarations.Length!=1)
            {
                rows.Add(new(scope,declarations.Length==0?"MISSING_DECLARATION":"CONFLICTING_DECLARATIONS",
                    null,null,null,null,null,null));continue;
            }
            var d=declarations[0];var pub=d.PublishedUtc-end;var lag=d.AvailableUtc-end;
            var status=lag>maxAvailabilityLag?"LATE_DECLARATION":d.Quality!="DECLARED_COMPLETE"?
                "QUALITY_UNCONFIRMED":"DECLARED_COMPLETE";
            bool usable=status=="DECLARED_COMPLETE";
            rows.Add(new(scope,status,d.Quality,pub,lag,usable?d.InflowMinorUnits:null,
                usable?d.OutflowMinorUnits:null,usable?d.InflowMinorUnits-d.OutflowMinorUnits:null));
        }
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_CAPITAL_FLOW_V1",StartUtc=start,EndUtc=end,AsOfUtc=asOf,
            MaxLagTicks=maxAvailabilityLag.Ticks,Roster=roster,Known=canonical
        })));
        return new(rows.All(x=>x.Status=="DECLARED_COMPLETE")?"DECLARED_FLOW_COMPARISON_ONLY":"EVIDENCE_INCOMPLETE",
            Array.AsReadOnly(rows.ToArray()),digest);
    }
    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
    private static bool Digest(string? s)=>s is {Length:64}&&s.All(c=>c is >='A' and <='F' or >='0' and <='9');
}
