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
    private const int MaxTaskStatuses=4;
    private const string BinaryStatusCollation="Latin1_General_100_BIN2";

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
            // Two set-based SQL reads, independent of the number of members.
            // Joining against the same registry under the serializable snapshot
            // preserves the old identity match without a huge parameter list.
            // Binary status plus byte length prevents case/space aliases from
            // collapsing into a valid enum in SQL's normal collation.
            var tasks=await (
                from task in db.AgentTasks.AsNoTracking()
                join member in db.OrganizationMembers.AsNoTracking() on task.Specialist equals member.Id
                group task by new{MemberId=member.Id,Status=EF.Functions.Collate(task.Status,BinaryStatusCollation),
                    StatusBytes=EF.Functions.DataLength(task.Status)} into g
                select new{g.Key.MemberId,g.Key.Status,g.Key.StatusBytes,Count=g.LongCount(),LastUtc=g.Max(x=>x.UpdatedUtc)})
                .OrderBy(x=>x.MemberId).ThenBy(x=>x.Status).ThenBy(x=>x.StatusBytes)
                .Take(MaxMembers*MaxTaskStatuses+1).ToListAsync(ct);
            var messages=await (
                from message in db.AgentMessages.AsNoTracking()
                join member in db.OrganizationMembers.AsNoTracking() on message.Sender equals member.Id
                group message by member.Id into g
                select new{MemberId=g.Key,Count=g.LongCount(),LastUtc=g.Max(x=>x.CreatedUtc)})
                .OrderBy(x=>x.MemberId).Take(MaxMembers+1).ToListAsync(ct);
            var ids=members.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
            if(tasks.Count>members.Count*MaxTaskStatuses||messages.Count>members.Count||
                tasks.Any(x=>!ids.Contains(x.MemberId)||x.Status is not ("Pending" or "Running" or "Completed" or "Failed")||
                    x.StatusBytes!=x.Status.Length*2||x.Count is <=0 or >int.MaxValue)||
                messages.Any(x=>!ids.Contains(x.MemberId)||x.Count is <=0 or >int.MaxValue))
                throw new InvalidOperationException("Organization activity aggregate unavailable.");
            var tasksByMember=tasks.ToLookup(x=>x.MemberId,StringComparer.Ordinal);
            var messagesByMember=messages.ToDictionary(x=>x.MemberId,StringComparer.Ordinal);
            var agents=new List<object>(members.Count);
            foreach(var member in members)
            {
                ct.ThrowIfCancellationRequested();
                var memberTasks=tasksByMember[member.Id].ToArray();
                if(memberTasks.Length>MaxTaskStatuses||
                    memberTasks.Select(x=>x.Status).Distinct(StringComparer.Ordinal).Count()!=memberTasks.Length)
                    throw new InvalidOperationException("Organization task aggregate invalid.");
                var sent=messagesByMember.GetValueOrDefault(member.Id);
                // Preserve existing metadata contract. No task/message content,
                // credential, or additional registry field is materialized.
                agents.Add(new{member.Id,member.Name,member.Role,member.State,member.ReportsTo,member.Asset,
                    heartbeat=heartbeat?.Read(member.Id)??new RacAgentHeartbeatMonitor.Snapshot(
                        member.Id,"NOT_OBSERVED",null,null,0,0,null,false),
                    taskCounts=memberTasks.Select(x=>new{x.Status,Count=(int)x.Count}).ToArray(),
                    lastTaskUtc=memberTasks.Select(x=>(DateTimeOffset?)x.LastUtc).Max(),
                    lastMessageUtc=sent?.LastUtc,messagesSent=(int)(sent?.Count??0)});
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
