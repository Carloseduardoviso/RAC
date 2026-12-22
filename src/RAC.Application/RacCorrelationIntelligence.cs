using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

// Descriptive analysis of declared observations, not a prediction or an allocation decision.
public static class RacCorrelationIntelligence
{
    private const int MaximumObservations=2000;
    private const int MaximumWindow=250;
    public sealed record Observation(DateTimeOffset PeriodEndUtc,DateTimeOffset PublishedUtc,decimal Return);
    public sealed record Series(string Id,string Category,string Currency,string MethodologyId,string SourceSha256,
        IReadOnlyList<Observation> Observations);
    public sealed record Window(DateTimeOffset FromUtc,DateTimeOffset ThroughUtc,int SampleSize,
        double? Pearson,string Status,int FirstTailCount,int SecondTailCount,int JointTailCount,
        decimal? SecondTailGivenFirst);
    public sealed record Result(string FirstId,string SecondId,string Currency,string MethodologyId,
        DateTimeOffset AsOfUtc,TimeSpan Interval,int WindowSize,decimal TailThreshold,
        string EvidenceSha256,IReadOnlyList<Window> Windows)
    {
        public bool CausalityEstablished=>false;
        public bool IndependentDataVerified=>false;
        public bool AllocationAuthorized=>false;
        public bool RiskChangeAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Result Analyze(Series first,Series second,TimeSpan interval,int windowSize,
        decimal tailThreshold,DateTimeOffset asOf,TimeSpan maxLatestAge)
    {
        if(interval<TimeSpan.FromMinutes(1)||interval>TimeSpan.FromDays(31)||
            windowSize<5||windowSize>MaximumWindow||tailThreshold< -1m||tailThreshold>=0m||
            asOf==default||maxLatestAge<=TimeSpan.Zero||maxLatestAge>TimeSpan.FromDays(366))
            throw new ArgumentException("Invalid correlation analysis dimensions.");
        asOf=asOf.ToUniversalTime();
        var a=Validate(first,interval,windowSize,asOf,maxLatestAge);
        var b=Validate(second,interval,windowSize,asOf,maxLatestAge);
        if(a.Id==b.Id||a.Currency!=b.Currency||a.MethodologyId!=b.MethodologyId||
            a.Observations.Count!=b.Observations.Count||
            a.Observations.Where((row,index)=>row.PeriodEndUtc!=b.Observations[index].PeriodEndUtc).Any())
            throw new ArgumentException("Distinct identities and exactly aligned comparable series are required.");

        var windows=new Window[a.Observations.Count-windowSize+1];
        for(var start=0;start<windows.Length;start++)
        {
            // Subtract an exact decimal origin before converting to double so that
            // tiny variations between nearly identical decimal inputs remain visible.
            var x=new double[windowSize];
            var y=new double[windowSize];
            var originX=a.Observations[start].Return;
            var originY=b.Observations[start].Return;
            var firstTail=0;var secondTail=0;var jointTail=0;
            for(var i=0;i<windowSize;i++)
            {
                var v=a.Observations[start+i].Return;
                var w=b.Observations[start+i].Return;
                x[i]=(double)(v-originX);
                y[i]=(double)(w-originY);
                if(v<=tailThreshold)firstTail++;
                if(w<=tailThreshold)secondTail++;
                if(v<=tailThreshold&&w<=tailThreshold)jointTail++;
            }
            var meanX=x.Average();var meanY=y.Average();
            double varianceX=0,varianceY=0,covariance=0;
            for(var i=0;i<windowSize;i++)
            {
                var dx=x[i]-meanX;var dy=y[i]-meanY;
                varianceX+=dx*dx;varianceY+=dy*dy;covariance+=dx*dy;
            }
            double? pearson=varianceX==0||varianceY==0?null:
                Math.Clamp(covariance/Math.Sqrt(varianceX*varianceY),-1d,1d);
            windows[start]=new(a.Observations[start].PeriodEndUtc,
                a.Observations[start+windowSize-1].PeriodEndUtc,windowSize,pearson,
                pearson.HasValue?"DECLARED_DESCRIPTIVE_ONLY":"INSUFFICIENT_VARIATION",
                firstTail,secondTail,jointTail,firstTail==0?null:(decimal)jointTail/firstTail);
        }
        var hash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_CORRELATION_EVIDENCE_V1",First=a,Second=b,AsOfUtc=asOf,
            IntervalTicks=interval.Ticks,WindowSize=windowSize,TailThreshold=tailThreshold,
            MaxLatestAgeTicks=maxLatestAge.Ticks
        })));
        return new(a.Id,b.Id,a.Currency,a.MethodologyId,asOf,interval,windowSize,tailThreshold,
            hash,Array.AsReadOnly(windows));
    }

    private static Series Validate(Series series,TimeSpan interval,int windowSize,DateTimeOffset asOf,
        TimeSpan maxLatestAge)
    {
        ArgumentNullException.ThrowIfNull(series);
        if(!CanonicalId(series.Id)||!CanonicalId(series.MethodologyId)||
            series.Category is not ("ASSET" or "SECTOR" or "CURRENCY" or "INSTITUTION" or "FACTOR")||
            series.Currency is not {Length:3}||series.Currency.Any(c=>c<'A'||c>'Z')||
            series.SourceSha256 is not {Length:64}||
            series.SourceSha256.Any(c=>!(c is >= '0' and <= '9' or >= 'A' and <= 'F'))||
            series.Observations is null||series.Observations.Count<windowSize||
            series.Observations.Count>MaximumObservations)
            throw new ArgumentException("Invalid declared series identity, source, or sample size.");
        var rows=series.Observations.ToArray();
        if(rows.Length<windowSize||rows.Length>MaximumObservations||rows.Any(row=>row is null||
            row.PeriodEndUtc==default||row.PublishedUtc<row.PeriodEndUtc||
            row.PublishedUtc>asOf||row.Return< -1m||row.Return>10m))
            throw new ArgumentException("Invalid or unavailable observations.");
        rows=rows.Select(row=>row with{PeriodEndUtc=row.PeriodEndUtc.ToUniversalTime(),
            PublishedUtc=row.PublishedUtc.ToUniversalTime()}).OrderBy(row=>row.PeriodEndUtc).ToArray();
        for(var i=1;i<rows.Length;i++)
            if(rows[i].PeriodEndUtc-rows[i-1].PeriodEndUtc!=interval)
                throw new ArgumentException("Observation periods must be unique and contiguous.");
        if(asOf-rows[^1].PeriodEndUtc>maxLatestAge)
            throw new ArgumentException("Latest observation is stale.");
        return series with{Observations=Array.AsReadOnly(rows)};
    }

    private static bool CanonicalId(string? value)=>value is {Length:>0 and <=96}&&
        value[0] is >= 'a' and <= 'z'&&value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
}
