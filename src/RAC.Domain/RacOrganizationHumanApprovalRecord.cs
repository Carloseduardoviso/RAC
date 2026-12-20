namespace RAC.Domain;

// Immutable audit declaration only; never an authenticated permission to provision.
public sealed class RacOrganizationHumanApprovalRecord
{
    public Guid Id { get; set; }
    public string ProposalId { get; set; } = "";
    public string ProposalSha256 { get; set; } = "";
    public Guid SubmittedById { get; set; }
    public string DeclaredRole { get; set; } = "";
    public string EvidenceReference { get; set; } = "";
    public bool DeclaredApproved { get; set; }
    public string VerificationStatus { get; set; } = "DECLARED_UNVERIFIED";
    public DateTimeOffset RecordedUtc { get; set; }
}
