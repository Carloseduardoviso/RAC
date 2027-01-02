using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

internal static class RacTaskLifecyclePilotBoundary
{
    internal static void Require(RacDbContext db)
    {
        // Inspect provider and connection metadata only, before a SQL operation.
        if(db.Database.ProviderName!="Microsoft.EntityFrameworkCore.SqlServer")
            throw new InvalidOperationException("Lifecycle history pilot requires a uniquely named disposable LocalDB database.");
        var connection=db.Database.GetDbConnection();
        const string prefix="RAC_TASK_LIFECYCLE_HISTORY_TEST_";
        if(!string.Equals(connection.DataSource,@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase) ||
           !connection.Database.StartsWith(prefix,StringComparison.Ordinal) ||
           !Guid.TryParseExact(connection.Database[prefix.Length..],"N",out _))
            throw new InvalidOperationException("Lifecycle history pilot requires a uniquely named disposable LocalDB database.");
    }
}

/// <summary>Read-only metadata export exclusively from the disposable pilot.
/// The document is not an authenticated source, activity or authority proof.</summary>
public sealed class RacTaskLifecyclePilotExport(IDbContextFactory<RacDbContext> factory)
{
    private const int MaxEvents=8192;
    private const int MaxBytes=4*1024*1024;
    private const string Migration="20270102000000_TaskLifecycleHistory";
    private const string Binary="Latin1_General_100_BIN2";

    public async Task<byte[]> ExportAsync(DateTimeOffset asOf,CancellationToken ct)
    {
        if(asOf.Offset!=TimeSpan.Zero||asOf>DateTimeOffset.UtcNow)
            throw new ArgumentException("Canonical nonfuture UTC cutoff required.",nameof(asOf));
        ct.ThrowIfCancellationRequested();
        await using var db=await factory.CreateDbContextAsync(ct);
        RacTaskLifecyclePilotBoundary.Require(db);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        if(!(await db.Database.GetAppliedMigrationsAsync(ct)).Contains(Migration,StringComparer.Ordinal))
            throw new InvalidOperationException("Pilot history migration unavailable.");

        // Read only five event fields and a SQL boolean for route consistency.
        // Exact route/length checks avoid case/trailing-space aliases; neither
        // description, task lease, message nor database identity is materialized.
        var rows=await (
            from e in db.TaskLifecycleEvents.AsNoTracking()
            join t in db.AgentTasks.AsNoTracking() on e.TaskId equals t.Id
            where e.OccurredUtc<=asOf
            orderby e.TaskId,e.Attempt,e.EventKind
            select new{e.TaskId,e.MemberId,e.Attempt,e.EventKind,e.OccurredUtc,
                Eligible=EF.Functions.Collate(t.Leader,Binary)=="ana"&&EF.Functions.DataLength(t.Leader)==6&&
                    EF.Functions.Collate(t.Specialist,Binary)=="lucas"&&EF.Functions.DataLength(t.Specialist)==10&&
                    EF.Functions.Collate(t.Description,Binary)=="EXCHANGE_HEALTH"&&EF.Functions.DataLength(t.Description)==30}
            ).Take(MaxEvents+1).ToArrayAsync(ct);
        if(rows.Length>MaxEvents||rows.Any(x=>!x.Eligible||x.MemberId!="lucas"))
            throw new InvalidOperationException("Pilot history scope or capacity unavailable.");

        var events=rows.Select(x=>new RacTaskLifecycleHistory.Event(x.TaskId,x.MemberId,x.Attempt,x.EventKind,x.OccurredUtc))
            .OrderBy(x=>x.TaskId.ToString("D"),StringComparer.Ordinal).ThenBy(x=>x.Attempt).ThenBy(x=>x.EventKind).ToArray();
        foreach(var group in events.GroupBy(x=>x.TaskId))
            _=RacTaskLifecycleHistory.Restore(group.Key,"lucas",group.ToArray());
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new
        {
            schema="RAC_DISPOSABLE_TASK_HISTORY_V1",scope="DISPOSABLE_LOCALDB_PILOT",asOf=Utc(asOf),
            originVerified=false,activityVerified=false,movementInferred=false,executionAuthorized=false,tradingAuthorized=false,
            events=events.Select(e=>new{taskId=e.TaskId.ToString("D"),memberId=e.MemberId,attempt=e.Attempt,
                kind=e.EventKind.ToString(),occurredUtc=Utc(e.OccurredUtc)}).ToArray()
        });
        if(bytes.Length>MaxBytes)throw new InvalidOperationException("Pilot export exceeds document capacity.");
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return bytes;
    }

    private static string Utc(DateTimeOffset value)=>value.ToString("yyyy-MM-ddTHH:mm:ss.fffffff'Z'",CultureInfo.InvariantCulture);
}