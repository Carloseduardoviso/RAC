namespace RAC.Application;

/// <summary>Fictional documentary date coverage only, never a tax rule evaluator.</summary>
public static class RacSyntheticFiscalReferenceTimeline
{
    public sealed record Reference(string Jurisdiction, string AssetClass, string ReferenceId,
        DateOnly From, DateOnly UntilExclusive, DateOnly? ReviewedOn);

    public sealed record Report(string Scope, string Status, int MatchingCount, int ReviewRecordedCount);

    public static Report Inspect(string jurisdiction, string assetClass, DateOnly day,
        IReadOnlyList<Reference> references)
    {
        ArgumentNullException.ThrowIfNull(references);
        if (!DemoLabel(jurisdiction) || !DemoLabel(assetClass) || day == default || references.Count > 100)
            throw new ArgumentException("Invalid fictional reference inventory.");
        var entries = references.ToArray();
        if (entries.Length > 100 || entries.Any(e => e is null || !DemoLabel(e.Jurisdiction) ||
            !DemoLabel(e.AssetClass) || !DemoLabel(e.ReferenceId) || e.From == default ||
            e.UntilExclusive <= e.From || e.ReviewedOn == DateOnly.MinValue) ||
            entries.Select(e => (e.Jurisdiction, e.AssetClass, e.ReferenceId)).Distinct().Count() != entries.Length)
            throw new ArgumentException("Invalid or duplicated fictional reference.");

        var matching = entries.Where(e => e.Jurisdiction == jurisdiction && e.AssetClass == assetClass &&
            day >= e.From && day < e.UntilExclusive).ToArray();
        var status = matching.Length switch
        {
            0 => "NO_REFERENCE",
            1 => "SINGLE_DECLARED_REFERENCE",
            _ => "OVERLAPPING_REFERENCES"
        };
        return new("SYNTHETIC_ONLY", status, matching.Length,
            matching.Count(e => e.ReviewedOn is { } reviewed && reviewed <= day));
    }

    private static bool DemoLabel(string? value) => value is { Length: > 5 and <= 40 } &&
        value.StartsWith("DEMO-", StringComparison.Ordinal) &&
        value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');
}
