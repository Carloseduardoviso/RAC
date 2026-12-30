using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacSyntheticExecutiveReport;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;
using Interval=RAC.Application.RacSyntheticCrisisIntervalSummary.Interval;
using Source=RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

namespace RAC.Application;

/// <summary>Projects declared, day-contained fictional service interruption intervals into report metrics.
/// Days without events must be explicitly present. No runtime data, external sources, or recovery execution.</summary>
public static class RacSyntheticIncidentReportSource
{
    public sealed record Day(DateOnly Date,IReadOnlyList<Interval> Intervals);
    public static IReadOnlyList<MetricKey> Metrics { get; }=Array.AsReadOnly(new MetricKey[]
    {
        new(Category.Incidents,"demo-incidents","COUNT"),
        new(Category.Incidents,"demo-unavailable-hours","HOURS"),
        new(Category.Incidents,"demo-concurrent-hours","HOURS"),
        new(Category.Incidents,"demo-peak-incidents","COUNT"),
        new(Category.Incidents,"demo-target-exceedances","COUNT")
    });

    public static IReadOnlyList<Source> Build(string environment,string portfolio,Window window,IReadOnlyList<Day> days)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(days);
        var span=window.EndExclusive.DayNumber-window.StartInclusive.DayNumber;
        if(environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||portfolio is not {Length:>5 and <=80}||
            !portfolio.StartsWith("demo-",StringComparison.Ordinal)||!portfolio.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-')||
            window.StartInclusive==default||span is <1 or >366||days.Count!=span)
            throw new ArgumentException("Invalid fictional reporting period.");
        var ordered=days.OrderBy(x=>x?.Date).ToArray();
        var canonical=new List<Day>();
        var allEvents=new HashSet<string>(StringComparer.Ordinal);
        int eventCount=0,unavailable=0,concurrent=0,peak=0,exceedances=0;
        for(var index=0;index<span;index++)
        {
            var day=ordered[index];
            if(day is null||day.Date!=window.StartInclusive.AddDays(index)||day.Intervals is null||
                day.Intervals.Count>100)
                throw new ArgumentException("Missing or ambiguous fictional day.");
            var intervals=day.Intervals.ToArray();
            var summary=RacSyntheticCrisisIntervalSummary.Summarize(intervals);
            if(intervals.Any(x=>!allEvents.Add(x.EventId)))
                throw new ArgumentException("Fictional event is repeated across days.");
            canonical.Add(new(day.Date,intervals.OrderBy(x=>x.EventId,StringComparer.Ordinal).ToArray()));
            eventCount+=summary.EventCount;unavailable+=summary.AnyUnavailableSeconds;
            concurrent+=summary.ConcurrentEventSeconds;peak=Math.Max(peak,summary.MaximumConcurrentEvents);
            exceedances+=summary.DeclaredTargetExceedances;
        }
        decimal Hours(int seconds)=>decimal.Round(seconds/3600m,6,MidpointRounding.AwayFromZero);
        decimal[] values=[eventCount,Hours(unavailable),Hours(concurrent),peak,exceedances];
        return Array.AsReadOnly(Metrics.Select((metric,index)=>new Source(environment,portfolio,window,metric,values[index],
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_SYNTHETIC_INCIDENT_REPORT_SOURCE_V1",Environment=environment,Portfolio=portfolio,
                Window=window,Metric=metric,Days=canonical
            }))))).ToArray());
    }
}
