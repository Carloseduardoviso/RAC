using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Descriptive arithmetic on declared, closed fictional aggregate volume buckets.
/// Not live order flow, market-impact modelling, a trading signal, prediction or execution.</summary>
public static class RacSyntheticVolumeDiagnostics
{
    public sealed record Bucket(DateTimeOffset StartUtc,DateTimeOffset EndUtc,DateTimeOffset AvailableUtc,
        long? BuyerVolume,long? SellerVolume,string EvidenceSha256);
    public sealed record Statistics(long BuyerVolume,long SellerVolume,decimal? VolumeWeightedImbalance,
        decimal? MeanDefinedBucketImbalance,int DefinedBuckets,int TotalBuckets);
    public sealed record Report(string Status,Statistics? Metrics,IReadOnlyList<string> Findings,string EvidenceSha256)
    {
        public bool TradingAuthorized=>false;
        public bool PredictionProvided=>false;
        public bool IndependentDataVerified=>false;
        public bool RecommendationProvided=>false;
    }

    public static Report Build(string mode,string seriesId,DateTimeOffset start,TimeSpan width,int count,
        DateTimeOffset asOf,TimeSpan maxAvailabilityLag,IReadOnlyList<Bucket> declarations)
    {
        ArgumentNullException.ThrowIfNull(declarations);
        if(mode!="SYNTHETIC_ONLY"||!DemoId(seriesId)||start==default||count is <2 or >168||
            width<TimeSpan.FromHours(1)||width>TimeSpan.FromDays(1)||maxAvailabilityLag<=TimeSpan.Zero||
            maxAvailabilityLag>TimeSpan.FromDays(7)||declarations.Count>1000)
            throw new ArgumentException("Invalid fictional closed volume scope.");
        start=start.ToUniversalTime();asOf=asOf.ToUniversalTime();
        DateTimeOffset end;
        try {end=start.AddTicks(checked(width.Ticks*count));}
        catch(ArgumentOutOfRangeException ex){throw new ArgumentException("Unsupported calendar.",ex);}
        if(end>asOf)throw new ArgumentException("All buckets must be closed.");
        var known=new List<Bucket>();
        foreach(var row in declarations)
        {
            ArgumentNullException.ThrowIfNull(row);
            if(row.AvailableUtc>asOf)continue;
            if(row.StartUtc<start||row.StartUtc>=end||row.EndUtc-row.StartUtc!=width||
                (row.StartUtc-start).Ticks%width.Ticks!=0||row.AvailableUtc<row.EndUtc||
                row.BuyerVolume is <0 or >1_000_000_000_000L||row.SellerVolume is <0 or >1_000_000_000_000L||
                !Digest(row.EvidenceSha256))
                throw new ArgumentException("Invalid known fictitious volume bucket.");
            known.Add(row with{StartUtc=row.StartUtc.ToUniversalTime(),EndUtc=row.EndUtc.ToUniversalTime(),
                AvailableUtc=row.AvailableUtc.ToUniversalTime()});
        }
        var canonical=known.Distinct().OrderBy(x=>x.StartUtc).ThenBy(x=>x.AvailableUtc)
            .ThenBy(x=>x.BuyerVolume).ThenBy(x=>x.SellerVolume).ThenBy(x=>x.EvidenceSha256,StringComparer.Ordinal).ToArray();
        var findings=new List<string>();
        long buy=0,sell=0;var ratios=new List<decimal>();
        for(int i=0;i<count;i++)
        {
            var at=start.AddTicks(width.Ticks*i);
            var rows=canonical.Where(x=>x.StartUtc==at).ToArray();
            if(rows.Length!=1){findings.Add((rows.Length==0?"MISSING_BUCKET:":"CONFLICTING_BUCKET:")+i);continue;}
            var row=rows[0];
            if(row.AvailableUtc-row.EndUtc>maxAvailabilityLag){findings.Add("LATE_BUCKET:"+i);continue;}
            if(row.BuyerVolume is not long b||row.SellerVolume is not long s)
            {findings.Add("UNKNOWN_CLASSIFICATION:"+i);continue;}
            buy+=b;sell+=s;
            if(b+s>0)ratios.Add((decimal)(b-s)/(b+s));
        }
        string hash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_VOLUME_DIAGNOSTICS_V1",SeriesId=seriesId,StartUtc=start,
            WidthTicks=width.Ticks,Count=count,AsOfUtc=asOf,MaxLagTicks=maxAvailabilityLag.Ticks,Known=canonical
        })));
        if(findings.Count>0)return new("EVIDENCE_INCOMPLETE",null,Array.AsReadOnly(findings.ToArray()),hash);
        return new("DECLARED_DESCRIPTIVE_ONLY",new(buy,sell,buy+sell==0?null:(decimal)(buy-sell)/(buy+sell),
            ratios.Count==0?null:ratios.Average(),ratios.Count,count),Array.Empty<string>(),hash);
    }

    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
    private static bool Digest(string? s)=>s is {Length:64}&&s.All(c=>c is >='A' and <='F' or >='0' and <='9');
}
