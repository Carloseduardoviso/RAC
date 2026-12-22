using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using System.Text.Json;

namespace RAC.Infrastructure;

// Isolated/manual organizational metadata, not registered in an API or worker.
// Membership never changes ReportsTo, role, agent state, credentials or execution.
public sealed class RacOrganizationDepartmentStore(IDbContextFactory<RacDbContext> factory)
{
    public sealed record DepartmentView(RacDepartmentPolicy.Department Department,IReadOnlyList<string> MemberIds);
    public sealed record Snapshot(IReadOnlyList<DepartmentView> Departments)
    {
        public bool RegistrationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public Task<bool> CreateAsync(string id,string name,IEnumerable<string> roles,CancellationToken ct)
    {
        ValidateId(id);
        var policy=RacDepartmentPolicy.Create(id,name,roles);
        var rolesJson=EncodeRoles(policy.Roles);
        return MutateAsync(async db=>{
            var existing=await db.OrganizationDepartments.SingleOrDefaultAsync(x=>x.Id==id,ct);
            if(existing is not null)
            {
                if(existing.Id!=id||existing.Name!=policy.Name||existing.RolesJson!=rolesJson||!existing.Active)
                    throw new InvalidOperationException("Conflicting department definition.");
                return false;
            }
            db.OrganizationDepartments.Add(new RacOrganizationDepartment{Id=id,Name=policy.Name,RolesJson=rolesJson,Active=true});
            Record(db,id,"CREATE",new {policy.Name,Roles=DecodeRoles(rolesJson)});
            return true;
        },ct);
    }

    public Task<bool> AssignAsync(string memberId,string departmentId,string? expectedDepartmentId,CancellationToken ct)
    {
        ValidateId(departmentId);
        if(expectedDepartmentId is not null)ValidateId(expectedDepartmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        return MutateAsync(async db=>{
            var target=await RequireAsync(db,departmentId,ct);
            var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memberId,ct);
            if(member is null||member.Id!=memberId||member.Essential||RacOrganization.Leaders.Any(x=>x.Id==memberId)||
                member.State!="REGISTERED"||!target.Active||!DecodeRoles(target.RolesJson).Contains(member.Role,StringComparer.Ordinal))
                throw new InvalidOperationException("Member or department is not eligible for assignment.");
            var assignment=await db.OrganizationDepartmentAssignments.SingleOrDefaultAsync(x=>x.MemberId==memberId,ct);
            if(assignment?.DepartmentId==departmentId)return false;
            if(assignment?.DepartmentId!=expectedDepartmentId)throw new InvalidOperationException("Department assignment changed.");
            if(await db.AgentTasks.AnyAsync(x=>(x.Leader==memberId||x.Specialist==memberId)&&(x.Status=="Pending"||x.Status=="Running"),ct))
                throw new InvalidOperationException("Outstanding tasks must be drained.");
            var paperSymbol=RacOrganizationPaperAsset.Resolve(member.Asset);
            if(member.Role=="PAPER_TRADING" && (paperSymbol is null||await db.PaperAccounts.AsNoTracking().CountAsync(ct)!=1||
               await db.PaperPositions.AnyAsync(x=>x.Symbol==paperSymbol,ct)))
                throw new InvalidOperationException("Open or unknown PAPER positions block transfer.");
            if(assignment is null)db.OrganizationDepartmentAssignments.Add(new RacOrganizationDepartmentAssignment{MemberId=memberId,DepartmentId=departmentId});
            else assignment.DepartmentId=departmentId;
            Record(db,departmentId,expectedDepartmentId is null?"ASSIGN":"TRANSFER",new {MemberId=memberId,PreviousDepartmentId=expectedDepartmentId});
            return true;
        },ct);
    }

    public Task<bool> DeactivateAsync(string id,CancellationToken ct)
    {
        ValidateId(id);
        return MutateAsync(async db=>{
            var department=await RequireAsync(db,id,ct);
            if(!department.Active)return false;
            var count=await db.OrganizationDepartmentAssignments.CountAsync(x=>x.DepartmentId==id,ct);
            department.Active=RacDepartmentPolicy.Deactivate(ToPolicy(department),count).Active;
            Record(db,id,"DEACTIVATE",new {AssignedMembers=count});
            return true;
        },ct);
    }

    public Task<bool> MergeAsync(string targetId,string sourceId,CancellationToken ct)
    {
        ValidateId(targetId);ValidateId(sourceId);
        return MutateAsync(async db=>{
            var target=await RequireAsync(db,targetId,ct);
            var source=await RequireAsync(db,sourceId,ct);
            var count=await db.OrganizationDepartmentAssignments.CountAsync(x=>x.DepartmentId==sourceId,ct);
            var merged=RacDepartmentPolicy.Merge(ToPolicy(target),ToPolicy(source),count);
            target.RolesJson=EncodeRoles(merged.Target.Roles);source.Active=merged.Source.Active;
            Record(db,targetId,"MERGE",new {SourceDepartmentId=sourceId,Roles=DecodeRoles(target.RolesJson)});
            return true;
        },ct);
    }

    public async Task<Snapshot> ReadAsync(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var departments=await db.OrganizationDepartments.AsNoTracking().OrderBy(x=>x.Id).ToListAsync(ct);
        var assignments=await db.OrganizationDepartmentAssignments.AsNoTracking().OrderBy(x=>x.MemberId).ToListAsync(ct);
        var byDepartment=assignments.ToLookup(x=>x.DepartmentId,StringComparer.Ordinal);
        var result=departments.Select(d=>new DepartmentView(ToPolicy(d),Array.AsReadOnly(byDepartment[d.Id].Select(x=>x.MemberId).ToArray()))).ToArray();
        await tx.CommitAsync(ct);
        return new(Array.AsReadOnly(result));
    }

    private async Task<bool> MutateAsync(Func<RacDbContext,Task<bool>> mutate,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Department lock unavailable', 1;",ct);
        var changed=await mutate(db);
        if(changed)await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return changed;
    }
    private static async Task<RacOrganizationDepartment> RequireAsync(RacDbContext db,string id,CancellationToken ct)
    {
        var result=await db.OrganizationDepartments.SingleOrDefaultAsync(x=>x.Id==id,ct);
        if(result is null||result.Id!=id)throw new InvalidOperationException("Unknown department.");
        return result;
    }
    private static void ValidateId(string id)
    {
        if(string.IsNullOrEmpty(id)||id.Length>80||id.Any(c=>!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
            throw new ArgumentException("Invalid canonical department ID.",nameof(id));
    }
    private static string EncodeRoles(IEnumerable<string> roles)
    {
        var result=roles.Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        if(result.Length==0||result.Length>256||result.Any(r=>string.IsNullOrEmpty(r)||r.Length>80||
            r.Any(c=>!(c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_'))))
            throw new ArgumentException("Invalid department role codes.");
        return JsonSerializer.Serialize(result);
    }
    private static string[] DecodeRoles(string json)
        =>JsonSerializer.Deserialize<string[]>(json)??throw new InvalidOperationException("Invalid department role evidence.");
    private static RacDepartmentPolicy.Department ToPolicy(RacOrganizationDepartment d)
        =>new(d.Id,d.Name,d.Active,d.Essential,Array.AsReadOnly(DecodeRoles(d.RolesJson)));
    private static void Record(RacDbContext db,string id,string kind,object evidence)
        =>db.OrganizationDepartmentEvents.Add(new RacOrganizationDepartmentEvent{Id=Guid.NewGuid(),DepartmentId=id,Kind=kind,
            EvidenceJson=JsonSerializer.Serialize(evidence),RecordedUtc=DateTimeOffset.UtcNow});
}
