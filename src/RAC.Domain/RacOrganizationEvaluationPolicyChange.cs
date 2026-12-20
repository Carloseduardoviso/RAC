namespace RAC.Domain;
public sealed class RacOrganizationEvaluationPolicyChange
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public int? PreviousSeconds { get; set; }
    public int? PreviousGaps { get; set; }
    public int IntervalSeconds { get; set; }
    public int RequiredGaps { get; set; }
    public DateTimeOffset RecordedUtc { get; set; }
}
