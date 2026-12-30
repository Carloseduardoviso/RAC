using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Descriptive arithmetic for one explicitly declared set of fictional, disjoint groups.
/// No selection, optimization, risk policy, prediction, execution or source retrieval.
/// </summary>
public static class RacSyntheticHistoricalGroupSummary
{
    private const long Max=1_000_000_000_000;
    public sealed record Sample(DateOnly Date,decimal Value);
    public sealed record Group(string Id,int Version,string PartitionId,string Currency,long CapitalMinor,
        long ExposureMinor,long CostsMinor,IReadOnlyList<Sample> Samples);
    public sealed record GroupRow(string Id,int Version,string PartitionId,long CapitalMinor,long ExposureMinor,long CostsMinor);
    public sealed record Correlation(string FirstId,string SecondId,int SampleCount,double? Pearson);
    public sealed record Result(string Currency,DateOnly AsOf,long DeclaredCapitalMinor,long DeclaredExposureMinor,
        long DeclaredCostsMinor,IReadOnlyList<GroupRow> Groups,IReadOnlyList<Correlation> Correlations,string EvidenceSha256)
    {
        public bool OptimizationPerformed=>false;
        public bool RecommendationProvided=>false;
        public bool TradingAuthorized=>false;
        public bool IndependentDataVerified=>false;
        public bool PartitionIndependenceVerified=>false;
    }

    public static Result Summarize(string mode,DateOnly asOf,IReadOnlyList<Group> groups)
    {
        if(mode!="SYNTHETIC_ONLY"||asOf==default||groups is null||groups.Count is <1 or >20)
            throw new ArgumentException("Bounded fictional groups required.");
        var canonical=new List<Group>(groups.Count);
        foreach(var g in groups)
        {
            if(g is null||!Demo(g.Id)||!Demo(g.PartitionId)||g.Version is <1 or >1000000||
               g.Currency is not ("BRL" or "USD" or "EUR")||!Amount(g.CapitalMinor)||
               !Amount(g.ExposureMinor)||!Amount(g.CostsMinor)||g.Samples is null||g.Samples.Count is <5 or >250)
                throw new ArgumentException("Invalid fictional group metadata.");
            var ss=g.Samples.ToArray();
            if(ss.Any(x=>x is null||x.Date==default||x.Date>asOf||x.Value is <-1m or >10m))
                throw new ArgumentException("Invalid declared sample.");
            ss=ss.OrderBy(x=>x.Date).ToArray();
            if(ss[^1].Date!=asOf||ss.Skip(1).Where((x,i)=>x.Date.DayNumber-ss[i].Date.DayNumber!=1).Any())
                throw new ArgumentException("Sample dates must be complete and contiguous.");
            canonical.Add(g with{Samples=Array.AsReadOnly(ss)});
        }
        var rows=canonical.OrderBy(g=>g.Id,StringComparer.Ordinal).ToArray();
        if(rows.Select(g=>g.Id).Distinct(StringComparer.Ordinal).Count()!=rows.Length||
           rows.Select(g=>g.PartitionId).Distinct(StringComparer.Ordinal).Count()!=rows.Length||
           rows.Any(g=>g.Currency!=rows[0].Currency||
               !g.Samples.Select(s=>s.Date).SequenceEqual(rows[0].Samples.Select(s=>s.Date))))
            throw new ArgumentException("Unique declared partitions, comparable currency and aligned samples required.");
        var pairs=new List<Correlation>();
        for(int i=0;i<rows.Length;i++)
            for(int j=i+1;j<rows.Length;j++)
            {
                var a=rows[i].Samples;var b=rows[j].Samples;
                var xs=a.Select(s=>(double)(s.Value-a[0].Value)).ToArray();
                var ys=b.Select(s=>(double)(s.Value-b[0].Value)).ToArray();
                double mx=xs.Average(),my=ys.Average(),vx=0,vy=0,cov=0;
                for(int k=0;k<xs.Length;k++)
                {
                    double dx=xs[k]-mx,dy=ys[k]-my;
                    vx+=dx*dx;vy+=dy*dy;cov+=dx*dy;
                }
                double? pearson=vx==0||vy==0?null:Math.Clamp(cov/Math.Sqrt(vx*vy),-1,1);
                pairs.Add(new(rows[i].Id,rows[j].Id,xs.Length,pearson));
            }
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_HISTORICAL_GROUP_SUMMARY_V1",AsOf=asOf,Groups=rows})));
        return new(rows[0].Currency,asOf,rows.Sum(g=>g.CapitalMinor),rows.Sum(g=>g.ExposureMinor),
            rows.Sum(g=>g.CostsMinor),Array.AsReadOnly(rows.Select(g=>new GroupRow(g.Id,g.Version,g.PartitionId,
                g.CapitalMinor,g.ExposureMinor,g.CostsMinor)).ToArray()),Array.AsReadOnly(pairs.ToArray()),digest);
    }
    private static bool Amount(long amount)=>amount is >=0 and <=Max;
    private static bool Demo(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
