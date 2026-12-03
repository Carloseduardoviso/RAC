namespace RAC.Domain;
public sealed class RacIndependentReviewerDeclarationRecord
{
    public Guid Id {get;set;}
    public Guid MemoryId {get;set;}
    public string SubmittedBy {get;set;}="";
    public string EvidenceId {get;set;}="";
    public string SourceSha256 {get;set;}="";
    public string DeclarationJson {get;set;}="";
    public string ScreeningStatus {get;set;}="";
    public string ReasonsJson {get;set;}="";
    public DateTimeOffset RecordedUtc {get;set;}
}
