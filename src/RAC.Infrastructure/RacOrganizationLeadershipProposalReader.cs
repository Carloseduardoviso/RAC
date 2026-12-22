using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RAC.Application;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Infrastructure;

// Creates only a planning document; the configured labels are not executor roles.
// No member, reservation, permission, training approval or credential is created.
public sealed class RacOrganizationLeadershipProposalReader(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Request(string Id,string Name,string Role,string DepartmentId,string ReportsTo,
        int MaxDirectReports,int MaxOutstandingTasks,string DemandEvidenceSha256);
    public sealed record Proposal(string Id,string Name,string Role,string DepartmentId,string ReportsTo,
        string State,string DemandEvidenceSha256,string ProposalSha256)
    {
        public bool RegistrationAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public async Task<Proposal> ProposeAsync(Request request,CancellationToken ct)
    {
        ValidateRequest(request);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var (proposal,_)=await ReadWithinTransactionAsync(db,request,ct);
        await tx.CommitAsync(ct);
        return proposal;
    }

    internal static void ValidateRequest(Request request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if(request.Id is not {Length:>8 and <=80}||!request.Id.StartsWith("virtual-",StringComparison.Ordinal)||
            request.Id.Any(c=>!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))||
            string.IsNullOrWhiteSpace(request.Name)||request.Name.Length>100||request.Name!=request.Name.Trim()||
            request.Name.Any(char.IsControl)||
            request.Role is not {Length:>5 and <=80}||!request.Role.StartsWith("LEAD_",StringComparison.Ordinal)||
            request.Role.Any(c=>!(c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_'))||
            request.DepartmentId is not {Length:>0 and <=80}||
            request.DepartmentId.Any(c=>!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))||
            string.IsNullOrWhiteSpace(request.ReportsTo)||request.ReportsTo.Length>80||
            request.ReportsTo!=request.ReportsTo.Trim()||request.ReportsTo.Any(char.IsControl)||
            request.DemandEvidenceSha256 is not {Length:64}||
            request.DemandEvidenceSha256.Any(c=>!(c is >= 'A' and <= 'F' or >= '0' and <= '9')))
            throw new ArgumentException("Invalid canonical leadership proposal.",nameof(request));

    }

    internal static async Task<(Proposal Proposal,string EvidenceJson)> ReadWithinTransactionAsync(
        RacDbContext db,Request request,CancellationToken ct)
    {
        ValidateRequest(request);
        if(db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel!=System.Data.IsolationLevel.Serializable)
            throw new InvalidOperationException("A serializable leadership proposal transaction is required.");
        var (current,json)=await RacOrganizationLeadershipDemandReader.ReadWithinTransactionAsync(db,
            request.MaxDirectReports,request.MaxOutstandingTasks,ct);
        if(current.EvidenceSha256!=request.DemandEvidenceSha256)
            throw new InvalidOperationException("Leadership demand changed.");
        var archived=await db.OrganizationLeadershipDemandEvidence.AsNoTracking()
            .SingleOrDefaultAsync(x=>x.EvidenceSha256==request.DemandEvidenceSha256,ct);
        if(archived is null||archived.EvidenceSha256!=request.DemandEvidenceSha256||archived.EvidenceJson!=json||
            archived.RecordedUtc>DateTimeOffset.UtcNow)
            throw new InvalidOperationException("Missing or inconsistent archived leadership evidence.");
        var supervisor=current.Leaders.SingleOrDefault(x=>x.LeaderId==request.ReportsTo);
        if(supervisor is null||supervisor.State is not ("REGISTERED" or "ACTIVE")||
            !(supervisor.DirectReportLimitExceeded||supervisor.TaskLimitExceeded))
            throw new InvalidOperationException("Eligible supervisor with an observed capacity gap required.");
        var department=await db.OrganizationDepartments.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==request.DepartmentId,ct);
        if(department is null||department.Id!=request.DepartmentId||!department.Active||
            !(JsonSerializer.Deserialize<string[]>(department.RolesJson)??[]).Contains(request.Role,StringComparer.Ordinal))
            throw new InvalidOperationException("Missing active configured leadership competency.");
        var members=await db.OrganizationMembers.AsNoTracking()
            .Select(x=>new RacOrganization.Agent(x.Id,x.Name,x.Role,x.ReportsTo)).ToListAsync(ct);
        if(members.Any(x=>string.Equals(x.Id,request.Id,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Proposed identity already registered.");
        members.Add(new RacOrganization.Agent(request.Id,request.Name,request.Role,request.ReportsTo));
        RacOrganizationHierarchy.Validate(members);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new{
            Schema="RAC_LEADERSHIP_PROPOSAL_V1",Request=request,Department=department.Id,department.Name,department.RolesJson,
            Supervisor=supervisor,State="PENDING_HOMOLOGATION"});
        var digest=Convert.ToHexString(SHA256.HashData(bytes));
        var result=new Proposal(request.Id,request.Name,request.Role,department.Id,request.ReportsTo,
            "PENDING_HOMOLOGATION",request.DemandEvidenceSha256,digest);
        return (result,System.Text.Encoding.UTF8.GetString(bytes));
    }
}
