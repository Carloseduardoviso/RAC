using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacSyntheticExecutiveReport;
using Quality=RAC.Application.RacSyntheticBatchQualityReconciliation;
using Batch=RAC.Application.RacSyntheticValidatedBatch;
using Registry=RAC.Application.RacSyntheticDataContractRegistry.Registry;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;
using Source=RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

namespace RAC.Application;

/// <summary>Projects exact-version validated fictional batch counts into read-only reports.
/// Counts describe declarations only, not verified content or execution of any disposition.</summary>
public static class RacSyntheticBatchQualityReportSource
{
    public static IReadOnlyList<MetricKey> Metrics { get; }=Array.AsReadOnly(new MetricKey[]
    {
        new(Category.Operations,"demo-batch-expected-rows","COUNT"),
        new(Category.Operations,"demo-batch-input-rows","COUNT"),
        new(Category.Operations,"demo-batch-retained-rows","COUNT"),
        new(Category.Operations,"demo-batch-duplicate-rows","COUNT"),
        new(Category.Operations,"demo-batch-quarantine-receipts","COUNT")
    });

    public static IReadOnlyList<Source> Build(string mode,string environment,string portfolio,Window window,
        Registry registry,string contractId,int version,Quality.Request request,IReadOnlyList<Batch.InputRow> input,
        IReadOnlyList<Quality.AcceptedRow> accepted,IReadOnlyList<Quality.QuarantineReceipt> quarantine)
    {
        ArgumentNullException.ThrowIfNull(window);
        var span=window.EndExclusive.DayNumber-window.StartInclusive.DayNumber;
        if(environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||!Demo(portfolio)||
            window.StartInclusive==default||span is <1 or >366)
            throw new ArgumentException("Invalid fictional batch reporting window.");
        var report=Batch.Evaluate(mode,registry,contractId,version,request,input,accepted,quarantine);
        decimal?[] values=[report.ExpectedSourceCount,report.InputCount,report.RetainedCount,
            report.DuplicateCount,report.QuarantinedCount];
        return Array.AsReadOnly(Metrics.Select((metric,index)=>new Source(environment,portfolio,window,metric,values[index],
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_SYNTHETIC_VALIDATED_BATCH_REPORT_SOURCE_V2",Environment=environment,Portfolio=portfolio,
                Window=window,Metric=metric,Review=report.EvidenceSha256
            }))))).ToArray());
    }

    private static bool Demo(string? value)=>value is {Length:>5 and <=80}&&value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >='a' and <='z' or >='0' and <= '9' or '-');
}