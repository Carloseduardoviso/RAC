using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

/// <summary>
/// Internal metadata reader for an already-authenticated RacSession owner.
/// Rechecks current persisted role/session, not ticket cryptography or caller
/// authentication. No endpoint, authorization grant, private memory or action.
/// </summary>
internal sealed class RacBrainDepartmentGraphReader(IDbContextFactory<RacDbContext> factory)
{
    private const string RegistryMigration="20261222182415_OrganizationDepartmentRegistry";
    private const string SessionScheme="RacSession";
    private const string SessionClaim="rac:session-id";
    private const int MaxMembers=500;
    internal sealed record RegistryMetadata(string[] Members,string OriginSha256,DateTimeOffset ObservedUtc);

    internal async Task<RacBrainSnapshot> ReadAsync(ClaimsPrincipal principal,string departmentId,int limit,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var owner=RequirePrincipal(principal);
        ValidateRequest(departmentId,limit);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var metadata=await ReadRegistryWithinTransactionAsync(db,owner,departmentId,limit,ct);

        var members=metadata.Members;
        var departmentNode="department-"+departmentId;
        var nodes=new List<RacBrainNodeClaim>(members.Length+1){new(departmentNode,"DEPARTMENT")};
        nodes.AddRange(members.Select(id=>new RacBrainNodeClaim("agent-"+id,"AGENT")));
        var relations=members.Select(id=>new RacBrainRelationClaim("agent-"+id,departmentNode,
            "MEMBER_OF","DECLARED_FACT")).ToArray();
        var scope=new RacBrainScope("DEPARTMENT",departmentId);
        var bundle=new RacBrainBundle(scope,"organization-registry","REGISTRY",departmentNode,
            metadata.OriginSha256,metadata.ObservedUtc,metadata.ObservedUtc.AddMinutes(1),nodes,relations);
        var snapshot=RacBrainKnowledgeGraph.Project(scope,[RacBrainKnowledgeGraph.Seal(bundle)],metadata.ObservedUtc);
        if(snapshot.Status!="SCOPED_METADATA_ONLY")
            throw new InvalidOperationException("Department registry graph projection was not complete.");
        await RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return snapshot;
    }

    // Shared by live graph and minimal receipt. Caller must hold a Serializable
    // transaction and authenticated owner identity; the same metadata and digest
    // are used for both consumers. IDs remain transient for receipt capture.
    internal static async Task<RegistryMetadata> ReadRegistryWithinTransactionAsync(RacDbContext db,
        (Guid OwnerId,Guid SessionId) owner,string departmentId,int limit,CancellationToken ct)
    {
        ValidateRequest(departmentId,limit);
        if(db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel!=IsolationLevel.Serializable)
            throw new InvalidOperationException("Serializable department graph transaction required.");
        // No password hash, username, credential or session record materialized.
        await RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,DateTimeOffset.UtcNow,ct);
        var applied=await db.Database.GetAppliedMigrationsAsync(ct);
        if(!applied.Contains(RegistryMigration,StringComparer.Ordinal))
            throw new InvalidOperationException("Organization department registry is not available.");

        var department=await db.OrganizationDepartments.AsNoTracking()
            .Where(x=>x.Id==departmentId)
            // Bound role metadata in SQL; an oversized definition must never
            // be materialized or mistaken for an empty/valid role set.
            .Select(x=>new{x.Id,x.Active,
                RolesJson=EF.Functions.DataLength(x.RolesJson)<=RacOrganizationDepartmentStore.MaxRoleMetadataBytes?x.RolesJson:null})
            .SingleOrDefaultAsync(ct);
        if(department is null||department.Id!=departmentId||!department.Active)
            throw new UnauthorizedAccessException("Department graph scope is not available.");
        var allowedRoles=RacOrganizationDepartmentStore.RequireCanonicalRoles(department.RolesJson)
            .ToHashSet(StringComparer.Ordinal);

        // A left join detects missing member references even if a database is
        // inconsistent. Do not fetch other department rows or private fields.
        var rows=await (from assignment in db.OrganizationDepartmentAssignments.AsNoTracking()
                        where assignment.DepartmentId==departmentId
                        join member in db.OrganizationMembers.AsNoTracking()
                            on assignment.MemberId equals member.Id into matches
                        from member in matches.DefaultIfEmpty()
                        orderby assignment.MemberId
                        select new {assignment.MemberId,assignment.DepartmentId,
                            MemberIdentity=member==null?null:member.Id,
                            RegisteredRole=member==null?null:member.Role})
            .Take(limit+1).ToArrayAsync(ct);
        if(rows.Length>limit)
            throw new InvalidOperationException("Department graph exceeds requested member capacity.");
        if(rows.Any(row=>row.DepartmentId!=departmentId||row.MemberIdentity!=row.MemberId||
            !ValidMemberId(row.MemberId)||row.RegisteredRole is null||!allowedRoles.Contains(row.RegisteredRole))||
            rows.Select(row=>row.MemberId).Distinct(StringComparer.Ordinal).Count()!=rows.Length)
            throw new InvalidOperationException("Department registry metadata is inconsistent.");

        var now=DateTimeOffset.UtcNow;
        await RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,now,ct);
        var members=rows.Select(row=>row.MemberId).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
        // Hash of exact selected registry metadata, not an event body, private
        // memory source or projection time. Other scopes do not affect it.
        var origin=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {Schema="RAC_BRAIN_DEPARTMENT_REGISTRY_V1",DepartmentId=departmentId,Active=true,MemberIds=members})));
        return new(members,origin,now);
    }

    internal static void ValidateRequest(string departmentId,int limit)
    {
        if(!ValidDepartmentId(departmentId)||limit is <1 or >MaxMembers)
            throw new ArgumentException("Invalid bounded department graph request.");
    }

    internal static (Guid OwnerId,Guid SessionId) RequirePrincipal(ClaimsPrincipal principal)
    {
        if(principal is null)throw new UnauthorizedAccessException("Authenticated owner session required.");
        var identities=principal.Identities.ToArray();
        if(identities.Length!=1||!identities[0].IsAuthenticated||
            identities[0].AuthenticationType!=SessionScheme)
            throw new UnauthorizedAccessException("Authenticated owner session required.");
        var identity=identities[0];
        var owners=identity.FindAll(ClaimTypes.NameIdentifier).Select(x=>x.Value).ToArray();
        var sessions=identity.FindAll(SessionClaim).Select(x=>x.Value).ToArray();
        var roles=identity.FindAll(ClaimTypes.Role).Select(x=>x.Value).ToArray();
        if(owners.Length!=1||sessions.Length!=1||roles.Length!=1||roles[0]!=RacRoles.Administrator||
            !Guid.TryParse(owners[0],out var ownerId)||ownerId==Guid.Empty||
            !Guid.TryParse(sessions[0],out var sessionId)||sessionId==Guid.Empty)
            throw new UnauthorizedAccessException("Authenticated owner session required.");
        return (ownerId,sessionId);
    }

    internal static async Task RequireActiveOwnerAsync(RacDbContext db,Guid ownerId,Guid sessionId,DateTimeOffset now,CancellationToken ct)
    {
        var owner=await db.Users.AsNoTracking().Where(x=>x.Id==ownerId)
            .Select(x=>new{x.Enabled,x.Role}).SingleOrDefaultAsync(ct);
        if(owner is null||!owner.Enabled||owner.Role!=RacRoles.Administrator||
            !await db.UserSessions.AsNoTracking().AnyAsync(x=>x.Id==sessionId&&x.UserId==ownerId&&x.ExpiresUtc>now,ct))
            throw new UnauthorizedAccessException("Active owner session required.");
    }

    private static bool ValidDepartmentId(string? id)=>id is {Length:>0 and <=80}&&
        char.IsAsciiLetterOrDigit(id[0])&&id.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
    private static bool ValidMemberId(string? id)=>id is {Length:>0 and <=80}&&
        char.IsAsciiLetterOrDigit(id[0])&&id.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
}
