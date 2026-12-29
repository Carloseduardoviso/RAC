namespace RAC.Application;

/// <summary>Descriptive arithmetic on fictional paired measurements; no actual benchmark or transport selection.</summary>
public static class RacSyntheticDeliverySampleComparison
{
    public sealed record Sample(string SampleId, int RecordCount, int BatchElapsedMilliseconds,
        int StreamElapsedMilliseconds);
    public sealed record Report(string Scope, int SampleCount, long DeclaredRecordCount,
        long BatchElapsedMilliseconds, long StreamElapsedMilliseconds,
        decimal BatchMillisecondsPerRecord, decimal StreamMillisecondsPerRecord,
        int EqualElapsedSamples, int StreamLongerSamples, int BatchLongerSamples);

    public static Report Compare(IReadOnlyList<Sample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.Count is < 1 or > 100)
            throw new ArgumentException("Invalid sample population.");
        var rows = samples.ToArray();
        if (rows.Length is < 1 or > 100 || rows.Any(s => s is null || !DemoLabel(s.SampleId) ||
            s.RecordCount is < 1 or > 1000000 || s.BatchElapsedMilliseconds is < 1 or > 86400000 ||
            s.StreamElapsedMilliseconds is < 1 or > 86400000) ||
            rows.Select(s => s.SampleId).Distinct(StringComparer.Ordinal).Count() != rows.Length)
            throw new ArgumentException("Invalid or duplicated fictional sample.");

        var count = rows.Sum(s => (long)s.RecordCount);
        var batch = rows.Sum(s => (long)s.BatchElapsedMilliseconds);
        var stream = rows.Sum(s => (long)s.StreamElapsedMilliseconds);
        return new("SYNTHETIC_ONLY", rows.Length, count, batch, stream, (decimal)batch / count,
            (decimal)stream / count, rows.Count(s => s.StreamElapsedMilliseconds == s.BatchElapsedMilliseconds),
            rows.Count(s => s.StreamElapsedMilliseconds > s.BatchElapsedMilliseconds),
            rows.Count(s => s.BatchElapsedMilliseconds > s.StreamElapsedMilliseconds));
    }

    private static bool DemoLabel(string? value) => value is { Length: > 5 and <= 40 } &&
        value.StartsWith("DEMO-", StringComparison.Ordinal) &&
        value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');
}
