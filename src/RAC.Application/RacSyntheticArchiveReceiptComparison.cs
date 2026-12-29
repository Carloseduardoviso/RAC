namespace RAC.Application;

/// <summary>Compares fictional archive declarations; neither reads nor preserves actual documents.</summary>
public static class RacSyntheticArchiveReceiptComparison
{
    public sealed record Entry(string DocumentId, string SourceId, string DeclaredSha256);
    public sealed record Report(string Scope, int ExpectedCount, int MatchingCount, int MissingCount,
        int ChangedCount, int AddedCount);

    public static Report Compare(IReadOnlyList<Entry> before, IReadOnlyList<Entry> after)
    {
        var expected = Snapshot(before);
        var observed = Snapshot(after);
        var missing = expected.Keys.Count(id => !observed.ContainsKey(id));
        var changed = expected.Keys.Count(id => observed.TryGetValue(id, out var item) && item != expected[id]);
        var added = observed.Keys.Count(id => !expected.ContainsKey(id));
        return new("SYNTHETIC_ONLY", expected.Count, expected.Count - missing - changed, missing, changed, added);
    }

    private static Dictionary<string, Entry> Snapshot(IReadOnlyList<Entry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count > 100) throw new ArgumentException("Invalid fictional population.");
        var rows = entries.ToArray();
        if (rows.Length > 100 || rows.Any(r => r is null || !DemoLabel(r.DocumentId) ||
            !DemoLabel(r.SourceId) || r.DeclaredSha256 is not { Length: 64 } ||
            !r.DeclaredSha256.All(c => c is >= 'A' and <= 'F' or >= '0' and <= '9')) ||
            rows.Select(r => r.DocumentId).Distinct(StringComparer.Ordinal).Count() != rows.Length)
            throw new ArgumentException("Invalid or duplicated fictional receipt.");
        return rows.ToDictionary(r => r.DocumentId, StringComparer.Ordinal);
    }

    private static bool DemoLabel(string? value) => value is { Length: > 5 and <= 40 } &&
        value.StartsWith("DEMO-", StringComparison.Ordinal) &&
        value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');
}
