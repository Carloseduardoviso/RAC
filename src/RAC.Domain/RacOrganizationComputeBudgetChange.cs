namespace RAC.Domain;
public sealed class RacOrganizationComputeBudgetChange
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public long? PreviousUnits { get; set; }
    public long ApprovedUnits { get; set; }
    public DateTimeOffset RecordedUtc { get; set; }
}
