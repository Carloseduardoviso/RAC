namespace RAC.Domain;
public sealed class RacHumanScientificDecisionRecord
{
    public Guid Id {get;set;}
    public Guid MemoryId {get;set;}
    public string EvidenceId {get;set;}="";
    public string PacketDigest {get;set;}="";
    public string HumanReviewerId {get;set;}="";
    public string Decision {get;set;}="";
    public string Justification {get;set;}="";
    public DateTimeOffset RecordedUtc {get;set;}
}
