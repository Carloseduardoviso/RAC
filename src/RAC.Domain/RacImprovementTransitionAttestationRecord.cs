namespace RAC.Domain;

// Records claims and source evidence for a pending transition request only.
// UNVERIFIED is mandatory until an independent ownership-verification protocol exists.
public sealed class RacImprovementTransitionAttestationRecord
{
    public Guid Id { get; set; }
    public Guid TransitionRequestId { get; set; }
    public string ProposalId { get; set; } = "";
    public string ProposalDigest { get; set; } = "";
    public string Kind { get; set; } = ""; // OWNER_EVIDENCE or INDEPENDENT_EVIDENCE
    public Guid ActorId { get; set; }
    public string ActorRole { get; set; } = "";
    public string EvidenceReference { get; set; } = "";
    public string EvidenceSha256 { get; set; } = "";
    public string Justification { get; set; } = "";
    public string VerificationStatus { get; set; } = "DECLARED_UNVERIFIED";
    public DateTimeOffset RecordedUtc { get; set; }
}
