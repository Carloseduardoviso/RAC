using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Descriptive matrix of fictional regional economic series.
/// The minimum and maximum are observed rolling-window values, not confidence intervals.
/// No retrieval, forecasting, causality, recommendation or financial action.</summary>
public static class RacSyntheticEconomicMatrix
{
    public sealed record Entry(string Region,string Kind,RacCorrelationIntelligence.Series Series);
    public sealed record Pair(string FirstId,string SecondId,string FirstRegion,string SecondRegion,
        string FirstKind,string SecondKind,double? LatestPearson,double? MinimumPearson,double? MaximumPearson,
        int DefinedWindows,int TotalWindows,int LatestSampleSize,string Status,string PairEvidenceSha256);
    public sealed record Report(IReadOnlyList<Pair> Pairs,string EvidenceSha256)
    {
        public string UncertaintyDescription => "EMPIRICAL_WINDOW_RANGE_NOT_CONFIDENCE_INTERVAL";
        public bool CausalityEstablished => false;
        public bool IndependentDataVerified => false;
        public bool TradingAuthorized => false;
        public bool RecommendationProvided => false;
    }

    public static Report Analyze(string mode,IReadOnlyList<Entry> entries,TimeSpan interval,int window,
        decimal tailThreshold,DateTimeOffset asOf,TimeSpan maxLatestAge)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if(mode!="SYNTHETIC_ONLY"||entries.Count is <4 or >12)
            throw new ArgumentException("Invalid synthetic economic matrix scope.");
        var rows=entries.ToArray();
        if(rows.Any(x=>x is null||x.Series is null||!DemoId(x.Region)||!DemoId(x.Series.Id)||
            x.Series.Category!=Category(x.Kind)||x.Series.Observations is null||
            x.Series.Observations.Count>366)||
            rows.Select(x=>x.Series.Id).Distinct(StringComparer.Ordinal).Count()!=rows.Length||
            rows.Select(x=>x.Kind).Distinct(StringComparer.Ordinal).Count()!=4)
            throw new ArgumentException("Four distinct fictional economic kinds and unique series are required.");
        rows=rows.OrderBy(x=>x.Series.Id,StringComparer.Ordinal).ToArray();
        var pairs=new List<Pair>();
        for(int i=0;i<rows.Length;i++)
        for(int j=i+1;j<rows.Length;j++)
        {
            var a=rows[i];var b=rows[j];
            var result=RacCorrelationIntelligence.Analyze(a.Series,b.Series,interval,window,tailThreshold,asOf,maxLatestAge);
            // All pairs use matching calendars and a common declared currency and methodology.
            // The complete matrix is returned only if every pair is valid.
            var defined=result.Windows.Where(x=>x.Pearson.HasValue).Select(x=>x.Pearson!.Value).ToArray();
            var latest=result.Windows[^1];
            pairs.Add(new(a.Series.Id,b.Series.Id,a.Region,b.Region,a.Kind,b.Kind,
                latest.Pearson,defined.Length==0?null:defined.Min(),defined.Length==0?null:defined.Max(),
                defined.Length,result.Windows.Count,latest.SampleSize,latest.Status,result.EvidenceSha256));
        }
        string digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_ECONOMIC_MATRIX_V1",Pairs=pairs
        })));
        return new(Array.AsReadOnly(pairs.ToArray()),digest);
    }

    private static string Category(string kind)=>kind switch
    {
        "COUNTRY"=>"FACTOR","CURRENCY"=>"CURRENCY","COMMODITY"=>"ASSET","SECTOR"=>"SECTOR",
        _=>throw new ArgumentException("Invalid economic kind.")
    };

    private static bool DemoId(string? value)=>value is {Length:>5 and <=80}&&
        value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
