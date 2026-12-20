namespace RAC.Domain;

// Compute-only ceiling; no financial authority.
public sealed class RacOrganizationComputeBudget
{
    public int Id { get; set; }
    public long ApprovedUnits { get; set; }
    public DateTimeOffset RecordedUtc { get; set; }
}
