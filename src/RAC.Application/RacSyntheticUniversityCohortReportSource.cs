using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacSyntheticExecutiveReport;
using Member=RAC.Application.RacSyntheticUniversityCohortReview.Member;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;
using Source=RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

namespace RAC.Application;

/// <summary>Closed-period descriptive fictional cohort coverage.
/// Counts never establish verified practice, competence, certification or assignment.</summary>
public static class RacSyntheticUniversityCohortReportSource
{
    public static IReadOnlyList<MetricKey> Metrics { get; }=Array.AsReadOnly(new MetricKey[]
    {
        new(Category.Learning,"demo-cohort-members","COUNT"),
        new(Category.Learning,"demo-cohort-curriculum-known","COUNT"),
        new(Category.Learning,"demo-cohort-curriculum-unknown","COUNT"),
        new(Category.Learning,"demo-cohort-required-assignments","COUNT"),
        new(Category.Learning,"demo-cohort-no-declarations","COUNT"),
        new(Category.Learning,"demo-cohort-recent-unverified","COUNT"),
        new(Category.Learning,"demo-cohort-stale-declarations","COUNT"),
        new(Category.Learning,"demo-cohort-review-recommended","COUNT")
    });

    public static IReadOnlyList<Source> Build(string environment,string portfolio,Window window,IReadOnlyList<Member> cohort)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(cohort);
        var span=window.EndExclusive.DayNumber-window.StartInclusive.DayNumber;
        if(environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||!Demo(portfolio)||
            window.StartInclusive==default||span is <1 or >366)
            throw new ArgumentException("Invalid fictional cohort reporting window.");
        var asOf=new DateTimeOffset(window.EndExclusive.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc)).AddTicks(-1);
        var report=RacSyntheticUniversityCohortReview.Evaluate(asOf,cohort);
        var canonical=cohort.OrderBy(x=>x.MemberId,StringComparer.Ordinal).Select(x=>new
        {
            x.MemberId,x.Role,
            Observations=x.Observations.Select(o=>o with
                {ObservedUtc=o.ObservedUtc.ToUniversalTime(),EvidenceSha256=o.EvidenceSha256.ToUpperInvariant()})
                .OrderBy(o=>o.ModuleId,StringComparer.Ordinal).ThenBy(o=>o.ObservedUtc)
                .ThenBy(o=>o.EvidenceSha256,StringComparer.Ordinal).ThenBy(o=>o.Passed).ToArray()
        }).ToArray();
        var cohortDigest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_COHORT_DECLARATIONS_V1",AsOf=asOf,Members=canonical,Report=report})));
        decimal[] values=[report.MemberCount,report.CurriculumMemberCount,report.UnknownCurriculumMembers,
            report.TotalRequiredModuleAssignments,report.Modules.Sum(x=>x.NoDeclarations),
            report.Modules.Sum(x=>x.RecentUnverified),report.Modules.Sum(x=>x.StaleDeclarations),
            report.Modules.Sum(x=>x.ReviewRecommended)];
        return Array.AsReadOnly(Metrics.Select((metric,index)=>new Source(environment,portfolio,window,metric,values[index],
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_SYNTHETIC_COHORT_REPORT_SOURCE_V1",Environment=environment,Portfolio=portfolio,
                Window=window,Metric=metric,Cohort=cohortDigest
            }))))).ToArray());
    }

    private static bool Demo(string? value)=>value is {Length:>5 and <=80}&&value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >='a' and <='z' or >='0' and <= '9' or '-');
}