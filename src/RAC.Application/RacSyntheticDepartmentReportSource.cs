using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacSyntheticExecutiveReport;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;
using Declaration=RAC.Application.RacSyntheticDepartmentPlanReview.Declaration;
using Source=RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

namespace RAC.Application;

/// <summary>Retrospective projection of fictional departmental plans and declarations.
/// Unknown totals remain null; no budget changes, evaluation of real people or organizational action.</summary>
public static class RacSyntheticDepartmentReportSource
{
    public static IReadOnlyList<MetricKey> Metrics { get; }=Array.AsReadOnly(new MetricKey[]
    {
        new(Category.Goals,"demo-department-planned-deliveries","COUNT"),
        new(Category.Goals,"demo-department-declared-deliveries","COUNT"),
        new(Category.Goals,"demo-department-planned-cost","BRL"),
        new(Category.Goals,"demo-department-declared-cost","BRL"),
        new(Category.Goals,"demo-department-cost-variance","BRL"),
        new(Category.Goals,"demo-department-count","COUNT"),
        new(Category.Goals,"demo-department-cost-observations","COUNT"),
        new(Category.Goals,"demo-department-delivery-observations","COUNT"),
        new(Category.Goals,"demo-department-targets-met","COUNT"),
        new(Category.Goals,"demo-department-targets-below","COUNT")
    });

    public static IReadOnlyList<Source> Build(string environment,string portfolio,Window window,
        IReadOnlyList<Declaration> declarations)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(declarations);
        var span=window.EndExclusive.DayNumber-window.StartInclusive.DayNumber;
        if(environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||!Demo(portfolio)||
            window.StartInclusive==default||span is <1 or >366)
            throw new ArgumentException("Invalid fictional department reporting window.");
        var end=window.EndExclusive.AddDays(-1);
        var report=RacSyntheticDepartmentPlanReview.Compare("SYNTHETIC_ONLY",window.StartInclusive,end,end,declarations);
        decimal?[] values=[report.Total.PlannedDeliveries,report.Total.DeclaredDeliveries,
            report.Total.PlannedCostCents/100m,report.Total.DeclaredCostCents/100m,report.Total.CostVarianceCents/100m,
            report.Rows.Count,report.CostObservations,report.DeliveryObservations,
            report.Rows.Count(x=>x.DeclaredDeliveries is long n&&n>=x.PlannedDeliveries),
            report.Rows.Count(x=>x.DeclaredDeliveries is long n&&n<x.PlannedDeliveries)];
        if(values.Any(x=>x is <-1_000_000_000_000m or >1_000_000_000_000m))
            throw new ArgumentException("Fictional aggregate exceeds report limit.");
        return Array.AsReadOnly(Metrics.Select((metric,index)=>new Source(environment,portfolio,window,metric,values[index],
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_SYNTHETIC_DEPARTMENT_REPORT_SOURCE_V1",Environment=environment,Portfolio=portfolio,
                Window=window,Metric=metric,Review=report.EvidenceSha256
            }))))).ToArray());
    }

    private static bool Demo(string? value)=>value is {Length:>5 and <=80}&&value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >='a' and <='z' or >='0' and <= '9' or '-');
}
