using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Api.Security;

// Existing owner-only activity projection consumed by the administrative
// panel and cadastral office view. Keep registry and SQL evidence within one
// serializable snapshot; heartbeat remains process-local, not a permission.
internal static class RacOrganizationActivityEndpoints
{
    private const string RegistryMigration="20261202004816_OrganizationRegistry";
    private const int MaxMembers=10000;

    internal static void MapRacOrganizationActivity(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/admin/agents/activity",ReadAsync)
            .WithMetadata(new RacUniversityCurriculumEndpoints.BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
    }

    private static async Task<IResult> ReadAsync(IDbContextFactory<RacDbContext> factory,HttpContext context,CancellationToken ct)
    {
        try
        {
            var (ownerId,sessionId)=RacUniversityCurriculumEndpoints.RequireOwnerPrincipal(context.User);
            await using var db=await factory.CreateDbContextAsync(ct);
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            await RacUniversityCurriculumEndpoints.RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
            if(!(await db.Database.GetAppliedMigrationsAsync(ct)).Contains(RegistryMigration,StringComparer.Ordinal))
                throw new InvalidOperationException("Organization registry unavailable.");
            var heartbeat=context.RequestServices.GetService<RacAgentHeartbeatMonitor>();
            var members=await db.OrganizationMembers.AsNoTracking().OrderBy(x=>x.Id).Take(MaxMembers+1)
                .Select(x=>new{x.Id,x.Name,x.Role,x.State,x.ReportsTo,x.Asset}).ToListAsync(ct);
            if(members.Count>MaxMembers||members.Any(x=>x.State is not ("REGISTERED" or "PENDING_HOMOLOGATION" or "ACTIVE" or "DRAINING")))
                throw new InvalidOperationException("Organization registry state or capacity unavailable.");
            RacOrganizationHierarchy.Validate(members.Select(x=>new RacOrganization.Agent(x.Id,x.Name,x.Role,x.ReportsTo)));
            var agents=new List<object>(members.Count);
            foreach(var member in members)
            {
                ct.ThrowIfCancellationRequested();
                // Preserve existing metadata contract and counts. No task or
                // message body, credential or new registry field materialized.
                var tasks=db.AgentTasks.AsNoTracking().Where(x=>x.Specialist==member.Id);
                var counts=await tasks.GroupBy(x=>x.Status)
                    .Select(g=>new{Status=g.Key,Count=g.Count()}).ToListAsync(ct);
                var lastTaskUtc=await tasks.MaxAsync(x=>(DateTimeOffset?)x.UpdatedUtc,ct);
                var sent=db.AgentMessages.AsNoTracking().Where(x=>x.Sender==member.Id);
                var lastMessageUtc=await sent.MaxAsync(x=>(DateTimeOffset?)x.CreatedUtc,ct);
                agents.Add(new{member.Id,member.Name,member.Role,member.State,member.ReportsTo,member.Asset,
                    heartbeat=heartbeat?.Read(member.Id)??new RacAgentHeartbeatMonitor.Snapshot(
                        member.Id,"NOT_OBSERVED",null,null,0,0,null,false),
                    taskCounts=counts,lastTaskUtc,lastMessageUtc,messagesSent=await sent.CountAsync(ct)});
            }
            var observedUtc=DateTimeOffset.UtcNow;
            await RacUniversityCurriculumEndpoints.RequireActiveOwnerAsync(db,ownerId,sessionId,observedUtc,ct);
            ct.ThrowIfCancellationRequested();await tx.CommitAsync(ct);
            return Results.Ok(new{agents,observedUtc,tradingAuthorized=false});
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException or ArgumentException)&&
            !ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }
}
