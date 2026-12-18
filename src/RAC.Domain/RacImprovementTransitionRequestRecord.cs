namespace RAC.Domain;

// Append-only request to examine a possible state transition.
// It NEVER mutates a proposal, authorizes implementation or enables financial operations.
public sealed class RacImprovementTransitionRequestRecord
{
    public Guid Id { get; set; }
    public string ProposalId { get; set; } = "";
    public string ProposalDigest { get; set; } = "";
    public string FromStatus { get; set; } = "";
    public string ToStatus { get; set; } = "";
    public Guid RequesterId { get; set; }
    public string RequesterRole { get; set; } = "";
    public string Justification { get; set; } = "";
    public DateTimeOffset RequestedUtc { get; set; }
}
