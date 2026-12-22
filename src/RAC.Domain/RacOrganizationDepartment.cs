namespace RAC.Domain;

// Organizational metadata only; no executor capabilities or financial authority.
public sealed class RacOrganizationDepartment
{
    public string Id {get;set;}="";
    public string Name {get;set;}="";
    public string RolesJson {get;set;}="[]";
    public bool Active {get;set;}=true;
    public bool Essential {get;set;}
}
public sealed class RacOrganizationDepartmentAssignment
{
    public string MemberId {get;set;}="";
    public string DepartmentId {get;set;}="";
}
public sealed class RacOrganizationDepartmentEvent
{
    public Guid Id {get;set;}
    public string DepartmentId {get;set;}="";
    public string Kind {get;set;}="";
    public string EvidenceJson {get;set;}="";
    public DateTimeOffset RecordedUtc {get;set;}
}
