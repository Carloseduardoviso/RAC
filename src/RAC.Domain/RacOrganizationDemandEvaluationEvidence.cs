namespace RAC.Domain;

// Scoped receipt of the collector's SQL demand snapshot. Not owner approval.
public sealed class RacOrganizationDemandEvaluationEvidence
{
    public Guid EvaluationId { get; set; }
    public DateTimeOffset RecordedUtc { get; set; }
    public DateTimeOffset PolicyRecordedUtc { get; set; }
    public int CapacityPerSpecialist { get; set; }
    public string GapsJson { get; set; } = "";
    public string EvidenceSha256 { get; set; } = "";
}