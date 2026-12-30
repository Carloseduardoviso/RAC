using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacSyntheticExecutiveReport;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;
using Work=RAC.Application.RacSyntheticWorkRecordReview.Record;
using Entry=RAC.Application.RacSyntheticDocumentRevisionReview.Entry;
using Source=RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

namespace RAC.Application;

/// <summary>Aggregates explicitly supplied fictional historical declarations from a closed period.
/// Matching declarations never establish competence, document truth, assignment or authority.</summary>
public static class RacSyntheticLearningReportSource
{
    public sealed record Document(DateOnly Date,Entry Entry);
    public static IReadOnlyList<MetricKey> Metrics { get; }=Array.AsReadOnly(new MetricKey[]
    {
        new(Category.Learning,"demo-work-records","COUNT"),
        new(Category.Learning,"demo-skill-declared-match","COUNT"),
        new(Category.Learning,"demo-skill-declared-different","COUNT"),
        new(Category.Learning,"demo-skill-declaration-missing","COUNT"),
        new(Category.Learning,"demo-tool-version-pairs","COUNT"),
        new(Category.Learning,"demo-document-records","COUNT"),
        new(Category.Learning,"demo-document-single-groups","COUNT"),
        new(Category.Learning,"demo-document-repeated-groups","COUNT"),
        new(Category.Learning,"demo-document-conflicting-groups","COUNT"),
        new(Category.Learning,"demo-document-declared-validated","COUNT")
    });

    public static IReadOnlyList<Source> Build(string environment,string portfolio,Window window,
        IReadOnlyList<Work> work,IReadOnlyList<Document> documents)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(documents);
        var span=window.EndExclusive.DayNumber-window.StartInclusive.DayNumber;
        bool InPeriod(DateOnly date)=>date>=window.StartInclusive&&date<window.EndExclusive;
        if(environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||!Demo(portfolio)||
            window.StartInclusive==default||span is <1 or >366||work.Count>1000||documents.Count>1000||
            work.Any(x=>x is null||!InPeriod(x.RecordedOn))||
            documents.Any(x=>x is null||x.Entry is null||!InPeriod(x.Date)))
            throw new ArgumentException("Invalid fictional learning report scope.");
        var workReport=RacSyntheticWorkRecordReview.Summarize("SYNTHETIC_ONLY",window.EndExclusive.AddDays(-1),work);
        var docReport=documents.Count==0?null:RacSyntheticDocumentRevisionReview.Review("SYNTHETIC_ONLY",
            documents.Select(x=>x.Entry).ToArray());
        var canonical=documents.OrderBy(x=>x.Entry.Id,StringComparer.Ordinal).ToArray();
        var groups=docReport?.Groups??Array.Empty<RacSyntheticDocumentRevisionReview.RevisionGroup>();
        decimal[] values=[
            workReport.Projects.Sum(x=>x.RecordCount),workReport.Projects.Sum(x=>x.MatchingSkillDeclarations),
            workReport.Projects.Sum(x=>x.DifferentSkillDeclarations),workReport.Projects.Sum(x=>x.MissingSkillDeclarations),
            workReport.ToolVersions.Count,canonical.Length,groups.Count(x=>x.Status=="SINGLE_VALUE"),
            groups.Count(x=>x.Status=="REPEATED_VALUE"),groups.Count(x=>x.Status=="CONFLICTING_VALUES"),
            canonical.Count(x=>x.Entry.DeclaredValidated)];
        return Array.AsReadOnly(Metrics.Select((metric,index)=>new Source(environment,portfolio,window,metric,values[index],
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_SYNTHETIC_LEARNING_REPORT_SOURCE_V1",Environment=environment,Portfolio=portfolio,
                Window=window,Metric=metric,Work=workReport.EvidenceSha256,Documents=canonical,
                DocumentReview=docReport?.EvidenceSha256
            }))))).ToArray());
    }

    private static bool Demo(string? value)=>value is {Length:>5 and <=80}&&value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >='a' and <='z' or >='0' and <= '9' or '-');
}
