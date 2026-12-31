using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacSyntheticExecutiveReport;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;
using Source=RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

namespace RAC.Application;

/// <summary>Read-only statistics for explicitly declared fictional equipment observations.
/// No telemetry collection, capacity inference, configuration or operational action.</summary>
public static class RacSyntheticEquipmentHistoryReportSource
{
    public sealed record Sample(DateTimeOffset ObservedUtc,decimal? CpuPercent,decimal? RamPercent,decimal? StoragePercent);

    public static IReadOnlyList<MetricKey> Metrics { get; }=Array.AsReadOnly(new MetricKey[]
    {
        new(Category.Operations,"demo-equipment-samples","COUNT"),
        new(Category.Operations,"demo-equipment-cpu-known","COUNT"),
        new(Category.Operations,"demo-equipment-cpu-unknown","COUNT"),
        new(Category.Operations,"demo-equipment-cpu-mean","PERCENT"),
        new(Category.Operations,"demo-equipment-ram-known","COUNT"),
        new(Category.Operations,"demo-equipment-ram-unknown","COUNT"),
        new(Category.Operations,"demo-equipment-ram-mean","PERCENT"),
        new(Category.Operations,"demo-equipment-storage-known","COUNT"),
        new(Category.Operations,"demo-equipment-storage-unknown","COUNT"),
        new(Category.Operations,"demo-equipment-storage-mean","PERCENT")
    });

    public static IReadOnlyList<Source> Build(string environment,string portfolio,Window window,
        string equipmentId,IReadOnlyList<Sample> samples)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(samples);
        var span=window.EndExclusive.DayNumber-window.StartInclusive.DayNumber;
        if(environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||!Demo(portfolio,"demo-")||
            !Demo(equipmentId,"demo-equipment-")||window.StartInclusive==default||span is <1 or >31||
            samples.Count>1000)
            throw new ArgumentException("Invalid fictional equipment reporting scope.");
        var start=new DateTimeOffset(window.StartInclusive.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc));
        var end=new DateTimeOffset(window.EndExclusive.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc));
        var snapshot=samples.Take(1001).ToArray();
        if(snapshot.Length!=samples.Count||snapshot.Length>1000||
            snapshot.Any(x=>x is null||x.ObservedUtc.Offset!=TimeSpan.Zero||
                x.ObservedUtc<start||x.ObservedUtc>=end))
            throw new ArgumentException("Invalid observation in fictional reporting window.");
        var ordered=snapshot.OrderBy(x=>x.ObservedUtc).ToArray();
        // Adapt only the three declared metrics. Other fields in the existing
        // history DTO are not inputs to this adapter and are never projected.
        var history=RacResourceHistorySummary.Summarize(equipmentId,start,end,ordered.Select(x=>
            new RacOperationalResourcePolicy.Snapshot(equipmentId,x.ObservedUtc,
                x.CpuPercent,x.RamPercent,x.StoragePercent,null,null,null,0,0)).ToArray());
        decimal?[] values=[history.SampleCount,history.Cpu.KnownCount,history.Cpu.UnknownCount,history.Cpu.Mean,
            history.Ram.KnownCount,history.Ram.UnknownCount,history.Ram.Mean,
            history.Storage.KnownCount,history.Storage.UnknownCount,history.Storage.Mean];
        var evidence=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_EQUIPMENT_HISTORY_V1",Environment=environment,Portfolio=portfolio,
            Window=window,Equipment=equipmentId,Samples=ordered
        })));
        return Array.AsReadOnly(Metrics.Select((metric,index)=>new Source(environment,portfolio,window,metric,values[index],
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_SYNTHETIC_EQUIPMENT_HISTORY_REPORT_SOURCE_V1",Environment=environment,Portfolio=portfolio,
                Window=window,Metric=metric,Review=evidence
            }))))).ToArray());
    }

    private static bool Demo(string? value,string prefix)=>value is {Length:<=80}&&value.Length>prefix.Length&&
        value.StartsWith(prefix,StringComparison.Ordinal)&&value.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
}