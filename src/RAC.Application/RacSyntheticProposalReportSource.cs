using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacSyntheticProposalReview;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;
using Source=RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

namespace RAC.Application;

/// <summary>Descriptive fictional proposal inventory for the read-only executive report.
/// Risk declarations and consistency flags are separate observations, not decisions.</summary>
public static class RacSyntheticProposalReportSource
{
    public static IReadOnlyList<MetricKey> Metrics { get; }=Array.AsReadOnly(new MetricKey[]
    {
        new(Category.Risks,"demo-proposals-reviewed","COUNT"),
        new(Category.Risks,"demo-proposal-risk-low","COUNT"),
        new(Category.Risks,"demo-proposal-risk-medium","COUNT"),
        new(Category.Risks,"demo-proposal-risk-high","COUNT"),
        new(Category.Risks,"demo-proposal-risk-unknown","COUNT"),
        new(Category.Risks,"demo-proposal-within-tolerance","COUNT"),
        new(Category.Risks,"demo-proposal-outside-tolerance","COUNT"),
        new(Category.Risks,"demo-proposal-insufficient-observations","COUNT")
    });

    public static IReadOnlyList<Source> Build(string environment,string portfolio,Window window,
        IReadOnlyList<Proposal> proposals)
    {
        ArgumentNullException.ThrowIfNull(window);
        var span=window.EndExclusive.DayNumber-window.StartInclusive.DayNumber;
        if(environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||!Demo(portfolio)||
            window.StartInclusive==default||span is <1 or >366)
            throw new ArgumentException("Invalid fictional proposal reporting window.");
        var report=Review("SYNTHETIC_ONLY",proposals);
        decimal[] values=
        [
            report.Rows.Count,
            report.Rows.Count(x=>x.DeclaredRisk==RiskLabel.Low),
            report.Rows.Count(x=>x.DeclaredRisk==RiskLabel.Medium),
            report.Rows.Count(x=>x.DeclaredRisk==RiskLabel.High),
            report.Rows.Count(x=>x.DeclaredRisk==RiskLabel.Unknown),
            report.Rows.Count(x=>x.Consistency=="WITHIN_DECLARED_TOLERANCE"),
            report.Rows.Count(x=>x.Consistency=="OUTSIDE_DECLARED_TOLERANCE"),
            report.Rows.Count(x=>x.Consistency=="INSUFFICIENT_OBSERVATIONS")
        ];
        return Array.AsReadOnly(Metrics.Select((metric,index)=>new Source(environment,portfolio,window,metric,values[index],
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_SYNTHETIC_PROPOSAL_REPORT_SOURCE_V1",Environment=environment,Portfolio=portfolio,
                Window=window,Metric=metric,Review=report.EvidenceSha256
            }))))).ToArray());
    }

    private static bool Demo(string? value)=>value is {Length:>5 and <=80}&&value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
}