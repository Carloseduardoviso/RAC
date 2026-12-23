using System.Diagnostics.Metrics;

namespace RAC.Infrastructure;

/// <summary>Fixed-size aggregate of source timestamp ages actually evaluated
/// during one coverage parse. No symbol, timepoint, raw body or header retained.</summary>
internal sealed class DanielTimestampAgeCounts
{
    private readonly long[] counts=new long[8];

    internal ReadOnlySpan<long> Counts=>counts;

    internal void Observe(TimeSpan age)
    {
        int bucket=age<TimeSpan.Zero ? 0 :
            age<=TimeSpan.FromSeconds(30) ? 1 :
            age<=TimeSpan.FromSeconds(60) ? 2 :
            age<=TimeSpan.FromSeconds(90) ? 3 :
            age<=TimeSpan.FromSeconds(120) ? 4 :
            age<=TimeSpan.FromSeconds(300) ? 5 :
            age<=TimeSpan.FromSeconds(900) ? 6 : 7;
        counts[bucket]++;
    }
}

/// <summary>In-process, bounded diagnostics only; no collector, exporter,
/// persistence, source authentication or claim of valid coverage.</summary>
internal static class DanielMarketCoverageMetrics
{
    private static readonly Meter Meter=new("RAC.DanielMarketCoverage","1.0");
    private static readonly Histogram<double> TickerDuration=Meter.CreateHistogram<double>(
        "rac.daniel.ticker.duration","ms","Elapsed existing ticker GET and decode attempt, including shared request-gate wait.");
    private static readonly Counter<long> TimestampAge=Meter.CreateCounter<long>(
        "rac.daniel.market.timestamp_age","{observation}","Aggregated relative source timestamps evaluated during completed coverage parsing.");
    private static readonly string[] Buckets={
        "future","0_30s","30_60s","60_90s","90_120s","120_300s","300_900s","over_900s"
    };

    internal static void RecordTickerDuration(TimeSpan duration,bool completed)
    {
        TickerDuration.Record(duration.TotalMilliseconds,new KeyValuePair<string,object?>("outcome",completed?"completed":"failed"));
    }

    internal static void RecordAges(DanielTimestampAgeCounts ages)
    {
        var counts=ages.Counts;
        for(int bucket=0;bucket<Buckets.Length;bucket++)
        {
            if(counts[bucket]==0) continue;
            try { TimestampAge.Add(counts[bucket],new KeyValuePair<string,object?>("bucket",Buckets[bucket])); } catch { }
        }
    }
}
