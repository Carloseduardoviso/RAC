using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacCorporateCostAttribution;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;
using Observation=RAC.Application.RacSyntheticEnergyCost.Observation;
using Source=RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

namespace RAC.Application;

/// <summary>Report projection of fictional declared energy estimates and coverage, not measured usage or actual cost.</summary>
public static class RacSyntheticEnergyReportSource
{
    public static IReadOnlyList<MetricKey> Metrics { get; }=Array.AsReadOnly(new MetricKey[]
    {
        new(Category.Costs,"demo-estimated-kwh","KWH"),
        new(Category.Costs,"demo-estimated-energy-cost","BRL"),
        new(Category.Costs,"demo-energy-meter-lines","COUNT"),
        new(Category.Costs,"demo-energy-covered-recipients","COUNT"),
        new(Category.Costs,"demo-energy-roster-recipients","COUNT")
    });

    public static IReadOnlyList<Source> Build(string environment,string portfolio,Window window,
        IReadOnlyList<Recipient> roster,IReadOnlyList<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(observations);
        var span=window.EndExclusive.DayNumber-window.StartInclusive.DayNumber;
        if(environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||!Demo(portfolio)||
            window.StartInclusive==default||span is <1 or >366||
            roster.Count is <1 or >1000||observations.Count is <1 or >1000||
            roster.Any(x=>x is null||!Demo(x.AgentId)||!Demo(x.ModelId))||
            observations.Any(x=>x is null||!Demo(x.Id)||!Demo(x.SourceKey)))
            throw new ArgumentException("Invalid fictional energy report source.");
        var period=new Period(window.StartInclusive,window.EndExclusive.AddDays(-1));
        var recipients=roster.OrderBy(x=>x.AgentId,StringComparer.Ordinal).ThenBy(x=>x.ModelId,StringComparer.Ordinal).ToArray();
        var rows=observations.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray();
        var result=RacSyntheticEnergyCost.Estimate("SYNTHETIC_ONLY",period,period.End,recipients,rows);
        // The underlying estimator has validated shares, weights, scope, duplicates and bounded allocation.
        var canonical=rows.Select(x=>x with{Shares=x.Shares.OrderBy(y=>y.Recipient.AgentId,StringComparer.Ordinal)
            .ThenBy(y=>y.Recipient.ModelId,StringComparer.Ordinal).ToArray()}).ToArray();
        decimal[] values=[result.TotalKwh,result.Attribution.TotalEstimatedCostCents/100m,rows.Length,
            result.Attribution.Rows.Count(x=>x.HasEstimatedCostEvidence),recipients.Length];
        return Array.AsReadOnly(Metrics.Select((metric,index)=>new Source(environment,portfolio,window,metric,values[index],
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_SYNTHETIC_ENERGY_REPORT_SOURCE_V1",Environment=environment,Portfolio=portfolio,
                Window=window,Metric=metric,Roster=recipients,Observations=canonical
            }))))).ToArray());
    }

    private static bool Demo(string? value)=>value is {Length:>5 and <=80}&&value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >='a' and <='z' or >='0' and <= '9' or '-');
}
