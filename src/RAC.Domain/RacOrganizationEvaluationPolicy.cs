namespace RAC.Domain;
public sealed class RacOrganizationEvaluationPolicy
{
    public int Id { get; set; }
    public int IntervalSeconds { get; set; }
    public int RequiredGaps { get; set; }
    public Guid OwnerId { get; set; }
    public DateTimeOffset RecordedUtc { get; set; }
}
