namespace RAC.Domain;

// Historical human opinion; not an approval of execution or financial activity.
public sealed class RacImprovementDecisionRecord
{
    public Guid Id { get; set; }
    public string ProposalId { get; set; } = "";
    public string ProposalDigest { get; set; } = "";
    public Guid ReviewerId { get; set; }
    public string ReviewerRole { get; set; } = "";
    public string Decision { get; set; } = "";
    public string Justification { get; set; } = "";
    public DateTimeOffset RecordedUtc { get; set; }
}
