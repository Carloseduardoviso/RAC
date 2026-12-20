namespace RAC.Domain;
public sealed class RacOrganizationDemandEvaluation
{
    public Guid Id { get; set; }
    public DateTimeOffset RecordedUtc { get; set; }
    public bool HasGap { get; set; }
}
