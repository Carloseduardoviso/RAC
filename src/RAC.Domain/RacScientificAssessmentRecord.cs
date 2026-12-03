namespace RAC.Domain;

// Append-only scientific assessment evidence. This record is not an approval.
public sealed class RacScientificAssessmentRecord
{
    public Guid Id { get; set; }
    public Guid MemoryId { get; set; }
    public string ReviewerId { get; set; } = "";
    public string EvidenceId { get; set; } = "";
    public string SourceSha256 { get; set; } = "";
    public string AssessmentJson { get; set; } = "";
    public string AssessmentStatus { get; set; } = "";
    public DateTimeOffset RecordedUtc { get; set; }
}
