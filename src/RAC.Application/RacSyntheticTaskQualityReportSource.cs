using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static RAC.Application.RacSyntheticExecutiveReport;
using Quality=RAC.Application.RacTaskQualityCostSummary;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;
using Source=RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

namespace RAC.Application;

/// <summary>Read-only projection of declared fictional task records, without people,
/// individual metrics, monetary totals, authority or operational actions.</summary>
public static class RacSyntheticTaskQualityReportSource
{
    public sealed record DeclaredCost(long AmountCents,bool Estimated);
    public sealed record TaskRecord(string TaskId,DateOnly RecordedOn,bool? ReviewAccepted,DeclaredCost? Cost);

    public static IReadOnlyList<MetricKey> Metrics { get; }=Array.AsReadOnly(new MetricKey[]
    {
        new(Category.Operations,"demo-task-record-count","COUNT"),
        new(Category.Operations,"demo-task-reviews-declared","COUNT"),
        new(Category.Operations,"demo-task-reviews-missing","COUNT"),
        new(Category.Operations,"demo-task-accepted-declared","COUNT"),
        new(Category.Operations,"demo-task-acceptance-percent","PERCENT"),
        new(Category.Operations,"demo-task-cost-measured-records","COUNT"),
        new(Category.Operations,"demo-task-cost-estimated-records","COUNT"),
        new(Category.Operations,"demo-task-cost-missing-records","COUNT")
    });

    public static IReadOnlyList<Source> Build(string environment,string portfolio,Window window,
        IReadOnlyList<TaskRecord> records)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(records);
        var span=window.EndExclusive.DayNumber-window.StartInclusive.DayNumber;
        if(environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||!Demo(portfolio,"demo-")||
            window.StartInclusive==default||span is <1 or >366||records.Count is <1 or >1000)
            throw new ArgumentException("Invalid fictional task reporting scope.");
        var snapshot=records.Take(1001).ToArray();
        if(snapshot.Length!=records.Count||snapshot.Length is <1 or >1000||
            snapshot.Any(x=>x is null||!Demo(x.TaskId,"demo-task-")||
                x.RecordedOn<window.StartInclusive||x.RecordedOn>=window.EndExclusive)||
            snapshot.Select(x=>x.TaskId).Distinct(StringComparer.Ordinal).Count()!=snapshot.Length)
            throw new ArgumentException("Invalid or duplicate fictional task records.");
        var ordered=snapshot.OrderBy(x=>x.TaskId,StringComparer.Ordinal).ToArray();
        var ids=ordered.ToDictionary(x=>x.TaskId,x=>new Guid(SHA256.HashData(
            Encoding.UTF8.GetBytes(x.TaskId)).AsSpan(0,16)),StringComparer.Ordinal);
        var report=Quality.Summarize(ids.Values.ToArray(),
            ordered.Where(x=>x.ReviewAccepted.HasValue).Select(x=>new Quality.QualityReview(ids[x.TaskId],x.ReviewAccepted!.Value)).ToArray(),
            ordered.Where(x=>x.Cost is not null).Select(x=>new Quality.CostObservation(ids[x.TaskId],x.Cost!.AmountCents,x.Cost!.Estimated)).ToArray());
        decimal?[] values=[report.TaskCount,report.ReviewedCount,report.TaskCount-report.ReviewedCount,
            report.AcceptedCount,report.AcceptancePercent,report.MeasuredCostCount,report.EstimatedCostCount,
            report.TaskCount-report.MeasuredCostCount-report.EstimatedCostCount];
        var evidence=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_TASK_RECORDS_V1",Environment=environment,Portfolio=portfolio,
            Window=window,Records=ordered
        })));
        return Array.AsReadOnly(Metrics.Select((metric,index)=>new Source(environment,portfolio,window,metric,values[index],
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_SYNTHETIC_TASK_QUALITY_REPORT_SOURCE_V1",Environment=environment,Portfolio=portfolio,
                Window=window,Metric=metric,Review=evidence
            }))))).ToArray());
    }

    private static bool Demo(string? value,string prefix)=>value is {Length:<=80}&&value.Length>prefix.Length&&
        value.StartsWith(prefix,StringComparison.Ordinal)&&value.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
}