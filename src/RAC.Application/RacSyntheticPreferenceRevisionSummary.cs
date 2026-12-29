namespace RAC.Application;

/// <summary>Documentary counts of fictional preference declarations, never operational settings.</summary>
public static class RacSyntheticPreferenceRevisionSummary
{
    public sealed record Revision(string PortfolioId, int Version, DateOnly RecordedOn,
        string ModeLabel, string ProfileReference, string NotificationReference);
    public sealed record Report(string Scope, int PortfolioCount, int RevisionCount, int ReadOnlyDeclarations,
        int AssistedDeclarations, int AutomaticDeclarations, int ProfileReferenceChanges, int NotificationReferenceChanges)
    {
        public bool OperationalModeChanged => false;
        public bool AccessAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public static Report Summarize(IReadOnlyList<Revision> revisions)
    {
        ArgumentNullException.ThrowIfNull(revisions);
        if (revisions.Count > 100) throw new ArgumentException("Invalid fictional population.");
        var rows = revisions.ToArray();
        if (rows.Length > 100 || rows.Any(r => r is null || !DemoLabel(r.PortfolioId) ||
            !DemoLabel(r.ProfileReference) || !DemoLabel(r.NotificationReference) ||
            r.RecordedOn == default || r.Version is < 1 or > 100 ||
            r.ModeLabel is not ("READ_ONLY" or "MANUAL_ASSISTED" or "AUTOMATIC_DECLARED")) ||
            rows.Select(r => (r.PortfolioId, r.Version)).Distinct().Count() != rows.Length)
            throw new ArgumentException("Invalid or duplicated fictional preference declaration.");

        var groups = rows.GroupBy(r => r.PortfolioId, StringComparer.Ordinal).ToArray();
        int profileChanges = 0, notificationChanges = 0;
        foreach (var group in groups)
        {
            var ordered = group.OrderBy(r => r.Version).ToArray();
            for (var i = 0; i < ordered.Length; i++)
            {
                if (ordered[i].Version != i + 1 ||
                    (i > 0 && ordered[i].RecordedOn < ordered[i - 1].RecordedOn))
                    throw new ArgumentException("Inconsistent fictional preference history.");
                if (i == 0) continue;
                if (ordered[i].ProfileReference != ordered[i - 1].ProfileReference) profileChanges++;
                if (ordered[i].NotificationReference != ordered[i - 1].NotificationReference) notificationChanges++;
            }
        }
        return new("SYNTHETIC_ONLY", groups.Length, rows.Length,
            rows.Count(r => r.ModeLabel == "READ_ONLY"), rows.Count(r => r.ModeLabel == "MANUAL_ASSISTED"),
            rows.Count(r => r.ModeLabel == "AUTOMATIC_DECLARED"), profileChanges, notificationChanges);
    }

    private static bool DemoLabel(string? value) => value is { Length: > 5 and <= 40 } &&
        value.StartsWith("DEMO-", StringComparison.Ordinal) &&
        value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');
}
