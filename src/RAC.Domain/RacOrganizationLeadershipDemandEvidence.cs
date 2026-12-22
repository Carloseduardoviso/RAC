namespace RAC.Domain;

// Advisory planning evidence only; never an approval or actual spend record.
public sealed class RacOrganizationLeadershipDemandEvidence
{
    public string EvidenceSha256 {get;set;}="";
    public string EvidenceJson {get;set;}="";
    public DateTimeOffset RecordedUtc {get;set;}
}
