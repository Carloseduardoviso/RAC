namespace RAC.Application;

/// <summary>Retrospective arithmetic on fictional time intervals only.</summary>
public static class RacSyntheticCrisisIntervalSummary
{
    public sealed record Interval(string EventId, int StartSecond, int EndSecond, int TargetSeconds);
    public sealed record Report(string Scope, int EventCount, int AnyUnavailableSeconds,
        int ConcurrentEventSeconds, int MaximumConcurrentEvents, int DeclaredTargetExceedances);

    public static Report Summarize(IReadOnlyList<Interval> intervals)
    {
        ArgumentNullException.ThrowIfNull(intervals);
        if (intervals.Count > 100) throw new ArgumentException("Invalid fictional population.");
        var rows = intervals.ToArray();
        if (rows.Length > 100 || rows.Any(r => r is null || !DemoLabel(r.EventId) ||
            r.StartSecond < 0 || r.EndSecond > 86400 || r.EndSecond <= r.StartSecond ||
            r.TargetSeconds is < 1 or > 86400) ||
            rows.Select(r => r.EventId).Distinct(StringComparer.Ordinal).Count() != rows.Length)
            throw new ArgumentException("Invalid or duplicated fictional interval.");

        var boundaries = rows.SelectMany(r => new[] { r.StartSecond, r.EndSecond }).Distinct().Order().ToArray();
        int any = 0, concurrent = 0, maximum = 0;
        for (var i = 0; i + 1 < boundaries.Length; i++)
        {
            var start = boundaries[i];
            var duration = boundaries[i + 1] - start;
            var active = rows.Count(r => r.StartSecond <= start && start < r.EndSecond);
            if (active > 0) any += duration;
            if (active > 1) concurrent += duration;
            maximum = Math.Max(maximum, active);
        }
        return new("SYNTHETIC_ONLY", rows.Length, any, concurrent, maximum,
            rows.Count(r => r.EndSecond - r.StartSecond > r.TargetSeconds));
    }

    private static bool DemoLabel(string? value) => value is { Length: > 5 and <= 40 } &&
        value.StartsWith("DEMO-", StringComparison.Ordinal) &&
        value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');
}
