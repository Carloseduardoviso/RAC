namespace RAC.Application;

/// <summary>Counts fictional dataset-card metadata; reads no dataset and authorizes no training.</summary>
public static class RacSyntheticDatasetDeclarationInventory
{
    public sealed record Entry(string DatasetId, int DeclaredRows, string? LicenseReference,
        string? SourceReference, string? ReviewReference);
    public sealed record Report(string Scope, int DatasetCount, long DeclaredRowCount, int CompleteMetadataCount,
        int MissingLicenseCount, int MissingSourceCount, int MissingReviewCount)
    {
        public bool SourceAuthenticated => false;
        public bool TrainingAuthorized => false;
    }

    public static Report Summarize(IReadOnlyList<Entry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if(entries.Count>100)throw new ArgumentException("Invalid fictional population.");
        var rows=entries.ToArray();
        if(rows.Length>100 || rows.Any(r=>r is null || !DemoLabel(r.DatasetId) || r.DeclaredRows is <0 or >1000000 ||
            !Optional(r.LicenseReference)||!Optional(r.SourceReference)||!Optional(r.ReviewReference)) ||
            rows.Select(r=>r.DatasetId).Distinct(StringComparer.Ordinal).Count()!=rows.Length)
            throw new ArgumentException("Invalid or duplicated fictional dataset declaration.");
        return new("SYNTHETIC_ONLY",rows.Length,rows.Sum(r=>(long)r.DeclaredRows),
            rows.Count(r=>r.LicenseReference is not null && r.SourceReference is not null && r.ReviewReference is not null),
            rows.Count(r=>r.LicenseReference is null),rows.Count(r=>r.SourceReference is null),
            rows.Count(r=>r.ReviewReference is null));
    }

    private static bool Optional(string? value)=>value is null || DemoLabel(value);
    private static bool DemoLabel(string? value)=>value is {Length:>5 and <=40} &&
        value.StartsWith("DEMO-",StringComparison.Ordinal) &&
        value.All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');
}
