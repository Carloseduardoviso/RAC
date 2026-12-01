namespace RAC.Application;

// Explicit prospective research cohorts; legacy identities remain immutable.
public sealed record IndependentResearchWindow(string Version, DateOnly Start)
{
    public DateOnly End => Start.AddMonths(6);
    public DateOnly FreezeStart => Start.AddMonths(-1);
    public static IndependentResearchWindow V1 { get; } = new("V1", new DateOnly(2026,12,1));
    public static IndependentResearchWindow V2 { get; } = new("V2", new DateOnly(2027,1,1));
    public bool CanFreeze(DateTimeOffset utc) => DateOnly.FromDateTime(utc.UtcDateTime) >= FreezeStart && DateOnly.FromDateTime(utc.UtcDateTime) < Start;
    public bool ContainsMonth(DateOnly month) => month.Day == 1 && month >= Start && month < End;
    public bool IsComplete(DateTimeOffset utc) => DateOnly.FromDateTime(utc.UtcDateTime) >= End;
}
