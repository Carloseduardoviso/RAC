namespace RAC.Domain;

// Recorded review evidence; identity authentication is a separate requirement.
public sealed class RacCollectiveMemoryReviewRecord
{
    public Guid MemoryId { get; set; }
    public string ReviewerId { get; set; } = "";
    public string EvidenceId { get; set; } = "";
    public bool Approved { get; set; }
    public DateTimeOffset RecordedUtc { get; set; }
}
