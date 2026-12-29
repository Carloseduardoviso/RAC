namespace RAC.Application;

/// <summary>Inventories declared dates of fictional notices only; no legal interpretation or monitoring.</summary>
public static class RacSyntheticRegulatoryNoticeInventory
{
    public sealed record Notice(string SourceId, string NoticeId, int Version,
        DateOnly PublishedOn, DateOnly EffectiveOn, DateOnly? ReviewedOn);

    public sealed record Report(string Scope, int PublishedCount, int EffectiveDateReachedCount,
        int DeclaredReviewedCount, int FuturePublicationCount, int SeriesWithVersionGaps);

    public static Report Inspect(DateOnly day, IReadOnlyList<Notice> notices)
    {
        ArgumentNullException.ThrowIfNull(notices);
        if (day == default || notices.Count > 100)
            throw new ArgumentException("Invalid fictional notice inventory.");
        var entries = notices.ToArray();
        if (entries.Length > 100 || entries.Any(n => n is null || !DemoLabel(n.SourceId) ||
            !DemoLabel(n.NoticeId) || n.Version is < 1 or > 1000000 ||
            n.PublishedOn == default || n.EffectiveOn < n.PublishedOn ||
            (n.ReviewedOn is { } review && review < n.PublishedOn)) ||
            entries.Select(n => (n.SourceId, n.NoticeId, n.Version)).Distinct().Count() != entries.Length)
            throw new ArgumentException("Invalid or duplicated fictional notice.");

        var series = entries.GroupBy(n => (n.SourceId, n.NoticeId)).ToArray();
        foreach (var group in series)
        {
            var ordered = group.OrderBy(n => n.Version).ToArray();
            for (var i = 1; i < ordered.Length; i++)
                if (ordered[i].PublishedOn < ordered[i - 1].PublishedOn)
                    throw new ArgumentException("Inconsistent fictional publication chronology.");
        }
        var published = entries.Where(n => n.PublishedOn <= day).ToArray();
        var gaps = published.GroupBy(n => (n.SourceId, n.NoticeId))
            .Count(g => g.OrderBy(n => n.Version).Select((n, i) => n.Version != i + 1).Any(x => x));
        return new("SYNTHETIC_ONLY", published.Length,
            published.Count(n => n.EffectiveOn <= day),
            published.Count(n => n.ReviewedOn is { } reviewed && reviewed <= day),
            entries.Length - published.Length, gaps);
    }

    private static bool DemoLabel(string? value) => value is { Length: > 5 and <= 40 } &&
        value.StartsWith("DEMO-", StringComparison.Ordinal) &&
        value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');
}
