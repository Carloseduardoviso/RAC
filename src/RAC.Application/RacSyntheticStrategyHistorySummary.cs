namespace RAC.Application;

/// <summary>Retrospective inventory of fictional labels, not a strategy lifecycle controller.</summary>
public static class RacSyntheticStrategyHistorySummary
{
    private static readonly string[] Labels =
        ["RESEARCH","TRAINING","HOMOLOGATION_DECLARED","ACTIVATION_DECLARED","MONITORING","SUSPENDED","RECOVERY","RETIRED"];
    public sealed record Entry(string SeriesId, int Version, DateOnly RecordedOn, string Label, string? ArchiveReference);
    public sealed record StateCount(string Label, int Count);
    public sealed record Report(string Scope, int SeriesCount, int EntryCount, IReadOnlyList<StateCount> StateCounts,
        int RetiredEntriesWithArchiveReference, int RetiredEntriesWithoutArchiveReference)
    {
        public bool StateChanged => false;
        public bool ArchiveVerified => false;
        public bool TradingAuthorized => false;
    }

    public static Report Summarize(IReadOnlyList<Entry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count > 100) throw new ArgumentException("Invalid fictional population.");
        var rows = entries.ToArray();
        if (rows.Length > 100 || rows.Any(r => r is null || !DemoLabel(r.SeriesId) ||
            r.RecordedOn == default || r.Version is < 1 or > 100 || !Labels.Contains(r.Label, StringComparer.Ordinal) ||
            (r.ArchiveReference is not null && !DemoLabel(r.ArchiveReference))) ||
            rows.Select(r => (r.SeriesId, r.Version)).Distinct().Count() != rows.Length)
            throw new ArgumentException("Invalid or duplicated fictional entry.");
        var groups = rows.GroupBy(r => r.SeriesId, StringComparer.Ordinal).ToArray();
        foreach (var group in groups)
        {
            var ordered=group.OrderBy(r=>r.Version).ToArray();
            for(var i=0;i<ordered.Length;i++)
                if(ordered[i].Version!=i+1 || (i>0 && ordered[i].RecordedOn<ordered[i-1].RecordedOn))
                    throw new ArgumentException("Inconsistent fictional history.");
        }
        var counts=Labels.Select(label=>new StateCount(label,rows.Count(r=>r.Label==label))).ToArray();
        var retired=rows.Where(r=>r.Label=="RETIRED").ToArray();
        return new("SYNTHETIC_ONLY",groups.Length,rows.Length,Array.AsReadOnly(counts),
            retired.Count(r=>r.ArchiveReference is not null),retired.Count(r=>r.ArchiveReference is null));
    }

    private static bool DemoLabel(string? value)=>value is {Length:>5 and <=40} &&
        value.StartsWith("DEMO-",StringComparison.Ordinal) &&
        value.All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');
}
