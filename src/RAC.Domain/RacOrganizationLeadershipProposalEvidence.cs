namespace RAC.Domain;

// Historical planning document, not membership, credential or approval.
public sealed class RacOrganizationLeadershipProposalEvidence
{
    public string ProposalSha256 {get;set;}="";
    public string DemandEvidenceSha256 {get;set;}="";
    public string ProposedMemberId {get;set;}="";
    public string State {get;set;}="PENDING_HOMOLOGATION";
    public string EvidenceJson {get;set;}="";
    public DateTimeOffset RecordedUtc {get;set;}
}
