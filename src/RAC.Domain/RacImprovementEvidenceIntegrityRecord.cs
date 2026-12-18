namespace RAC.Domain;

// Append-only evidence that server-computed bytes match a declared SHA-256.
// A matching hash NEVER verifies provenance, ownership, signatures or financial authority.
public sealed class RacImprovementEvidenceIntegrityRecord
{
    public Guid Id { get; set; }
    public Guid AttestationId { get; set; }
    public Guid TransitionRequestId { get; set; }
    public string ProposalId { get; set; } = "";
    public string ProposalDigest { get; set; } = "";
    public Guid CheckerId { get; set; }
    public string CheckerRole { get; set; } = "";
    public string DeclaredSha256 { get; set; } = "";
    public string CalculatedSha256 { get; set; } = "";
    public int ByteCount { get; set; }
    public string Result { get; set; } = "HASH_MATCH_ONLY";
    public DateTimeOffset CheckedUtc { get; set; }
}
