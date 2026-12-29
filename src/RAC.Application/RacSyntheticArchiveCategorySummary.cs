namespace RAC.Application;

/// <summary>Counts caller-declared categories of fictional documents only.</summary>
public static class RacSyntheticArchiveCategorySummary
{
    private static readonly string[] Categories =
        ["IMMEDIATE", "SHORT_TERM", "LONG_TERM", "INSTITUTIONAL", "SCIENTIFIC", "HISTORICAL", "OBSOLETE", "QUARANTINE"];

    public sealed record Entry(string DocumentId, string Category, int DeclaredBytes);
    public sealed record CategoryTotal(string Category, int Count, long DeclaredBytes);
    public sealed record Report(string Scope, int TotalCount, long TotalDeclaredBytes,
        IReadOnlyList<CategoryTotal> Categories);

    public static Report Summarize(IReadOnlyList<Entry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count > 100) throw new ArgumentException("Invalid fictional population.");
        var rows = entries.ToArray();
        if (rows.Length > 100 || rows.Any(r => r is null || !DemoLabel(r.DocumentId) ||
            !Categories.Contains(r.Category, StringComparer.Ordinal) || r.DeclaredBytes is < 0 or > 100000000) ||
            rows.Select(r => r.DocumentId).Distinct(StringComparer.Ordinal).Count() != rows.Length)
            throw new ArgumentException("Invalid or duplicated fictional document.");

        var totals = Categories.Select(category =>
        {
            var matching = rows.Where(r => r.Category == category).ToArray();
            return new CategoryTotal(category, matching.Length, matching.Sum(r => (long)r.DeclaredBytes));
        }).ToArray();
        return new("SYNTHETIC_ONLY", rows.Length, totals.Sum(t => t.DeclaredBytes), Array.AsReadOnly(totals));
    }

    private static bool DemoLabel(string? value) => value is { Length: > 5 and <= 40 } &&
        value.StartsWith("DEMO-", StringComparison.Ordinal) &&
        value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');
}
