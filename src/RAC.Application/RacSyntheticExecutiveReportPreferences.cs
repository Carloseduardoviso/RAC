using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;

namespace RAC.Application;

/// <summary>Read-only preferences for an explicit fictional report preview.
/// These are not stored, scheduled, delivered or applied to operational accounts.</summary>
public static class RacSyntheticExecutiveReportPreferences
{
    public sealed record Selection(Cadence Frequency,int PeriodCount,IReadOnlyList<Category> Categories);
    public sealed record Plan(RacExecutiveReportPeriods.Report Calendar,IReadOnlyList<Category> Categories);
    public sealed record PreviewMetric(Window Period,string Category,string Name,string Unit,string Value,string EvidenceSha256);
    public sealed record PreviewResult(RacExecutiveReportPeriods.Report Calendar,IReadOnlyList<Category> Categories,
        IReadOnlyList<Window> MissingPeriods,RacSyntheticExecutiveReportPackage.Export Package,IReadOnlyList<PreviewMetric> Metrics)
    {
        public bool ReportDelivered=>false;
        public bool ScheduleCreated=>false;
        public bool NotificationsAuthorized=>false;
        public bool PreferencesPersisted=>false;
    }

    public static Plan Build(Selection selection,DateOnly asOfExclusive)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if(selection.Categories is null||selection.Categories.Count is <1 or >10||
            selection.Categories.Any(category=>!Enum.IsDefined(category))||
            selection.Categories.Distinct().Count()!=selection.Categories.Count)
            throw new ArgumentException("Select distinct known fictional report categories.");
        var calendar=RacExecutiveReportPeriods.Build(selection.Frequency,asOfExclusive,selection.PeriodCount);
        return new(calendar,Array.AsReadOnly(selection.Categories.OrderBy(x=>x.ToString(),StringComparer.Ordinal).ToArray()));
    }
}
