using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacSyntheticExecutiveReport;
using Entry=RAC.Application.RacSyntheticArchiveLifecycle.Entry;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;
using Source=RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

namespace RAC.Application;

/// <summary>Read-only counts of fictional archived documents as of a closed reporting period.
/// Counts are snapshots, not flows or authority to archive or delete.</summary>
public static class RacSyntheticArchiveReportSource
{
    public static IReadOnlyList<MetricKey> Metrics { get; } = Array.AsReadOnly(new MetricKey[]
    {
        new(Category.Operations,"demo-archive-documents","COUNT"),
        new(Category.Operations,"demo-archive-review-due","COUNT"),
        new(Category.Operations,"demo-archive-review-not-due","COUNT"),
        new(Category.Operations,"demo-archive-protected","COUNT"),
        new(Category.Operations,"demo-archive-review-unknown","COUNT")
    });

    public static IReadOnlyList<Source> Build(string environment,string portfolio,Window window,IReadOnlyList<Entry> entries)
    {
        ArgumentNullException.ThrowIfNull(window);
        var span=window.EndExclusive.DayNumber-window.StartInclusive.DayNumber;
        if(environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||!Demo(portfolio)||
            window.StartInclusive==default||span is <1 or >366)
            throw new ArgumentException("Invalid fictional archive reporting window.");
        var report=RacSyntheticArchiveLifecycle.Review(window.EndExclusive.AddDays(-1),entries);
        decimal[] values=[report.TotalCount,report.Categories.Sum(x=>x.Due),report.Categories.Sum(x=>x.NotDue),
            report.Categories.Sum(x=>x.Protected),report.Categories.Sum(x=>x.Unknown)];
        return Array.AsReadOnly(Metrics.Select((metric,index)=>new Source(environment,portfolio,window,metric,values[index],
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_SYNTHETIC_ARCHIVE_REPORT_SOURCE_V1",Environment=environment,Portfolio=portfolio,
                Window=window,Metric=metric,Review=report.EvidenceSha256
            }))))).ToArray());
    }

    private static bool Demo(string? value)=>value is {Length:>5 and <=80}&&value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
}