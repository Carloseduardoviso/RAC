namespace RAC.Domain;

// Authenticated declaration, not verified training or executor permission.
public sealed class RacOrganizationTrainingAssessmentRecord
{
    public string AssessmentSha256 {get;set;}="";
    public string MemberId {get;set;}="";
    public string PlanId {get;set;}="";
    public Guid SubmittedById {get;set;}
    public string AssessmentStatus {get;set;}="";
    public string VerificationStatus {get;set;}="DECLARED_UNVERIFIED";
    public string EvidenceJson {get;set;}="";
    public DateTimeOffset RecordedUtc {get;set;}
}
