using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

public sealed class RacAgentTaskStore(IDbContextFactory<RacDbContext> factory,bool recordLifecycleHistory=false)
{
    // This opt-in pilot is deliberately restricted to unique local test DBs.
    // Existing DI callers keep their original behaviour by default.
    private async Task<RacDbContext> CreateContextAsync(CancellationToken ct)
    {
        var db=await factory.CreateDbContextAsync(ct);
        if(!recordLifecycleHistory)return db;
        try
        {
            var connection=db.Database.GetDbConnection();
            const string prefix="RAC_TASK_LIFECYCLE_HISTORY_TEST_";
            if(db.Database.ProviderName!="Microsoft.EntityFrameworkCore.SqlServer" ||
               !string.Equals(connection.DataSource,@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase) ||
               !connection.Database.StartsWith(prefix,StringComparison.Ordinal) ||
               !Guid.TryParseExact(connection.Database[prefix.Length..],"N",out _))
                throw new InvalidOperationException("Lifecycle history pilot requires a uniquely named disposable LocalDB database.");
            return db;
        }
        catch {await db.DisposeAsync();throw;}
    }

    private async Task<RacTaskLifecycleEventRecord?> StageHistoryAsync(RacDbContext db,RacAgentTask before,
        RacAgentTask after,RacTaskLifecycleHistory.Kind kind,CancellationToken ct)
    {
        if(!recordLifecycleHistory)return null;
        var entry=RacTaskLifecycleEventFactory.FromTransition(before,after,kind);
        if(entry is null)return null;
        var rows=await db.TaskLifecycleEvents.AsNoTracking().Where(x=>x.TaskId==entry.TaskId)
            .OrderBy(x=>x.Attempt).ThenBy(x=>x.EventKind).Take(2*RacTaskLifecycle.MaxAttempts+1).ToArrayAsync(ct);
        var history=RacTaskLifecycleHistory.Restore(entry.TaskId,entry.MemberId,rows
            .Select(x=>new RacTaskLifecycleHistory.Event(x.TaskId,x.MemberId,x.Attempt,x.EventKind,x.OccurredUtc)).ToArray());
        var next=RacTaskLifecycleHistory.Append(history,entry);
        if(ReferenceEquals(next,history))
            throw new InvalidOperationException("Task state must not replay an already persisted transition.");
        var row=new RacTaskLifecycleEventRecord{TaskId=entry.TaskId,MemberId=entry.MemberId,
            Attempt=entry.Attempt,EventKind=entry.EventKind,OccurredUtc=entry.OccurredUtc};
        db.TaskLifecycleEvents.Add(row);
        return row;
    }

    // Pilot transactions lock the task/range for update before reading history.
    // This avoids shared→exclusive conversion deadlocks across concurrent claims.
    private IQueryable<RacAgentTaskRecord> TasksForTransition(RacDbContext db)=>
        recordLifecycleHistory
            ? db.AgentTasks.FromSqlRaw("SELECT * FROM rac.AgentTasks WITH (UPDLOCK,HOLDLOCK)")
            : db.AgentTasks;

    private static RacAgentTask Map(RacAgentTaskRecord r) => new(r.Id,r.Leader,r.Specialist,
        r.Description,Enum.Parse<RacTaskStatus>(r.Status),r.Attempts,r.UpdatedUtc,r.LeaseId,r.LeaseUntilUtc);

    private static void Apply(RacAgentTaskRecord r,RacAgentTask t)
    {
        r.Status=t.Status.ToString(); r.Attempts=t.Attempts; r.UpdatedUtc=t.UpdatedUtc;
        r.LeaseId=t.LeaseId; r.LeaseUntilUtc=t.LeaseUntilUtc;
    }

    public async Task<RacAgentTask> EnqueueAsync(string leader,string specialist,string description,CancellationToken ct)
    {
        var t=RacTaskLifecycle.Create(leader,specialist,description,DateTimeOffset.UtcNow);
        var r=new RacAgentTaskRecord { Id=t.Id,Leader=t.Leader,Specialist=t.Specialist,Description=t.Description };
        Apply(r,t);
        await using var db=await CreateContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        if(!await RacOrganizationTaskAdmission.AllowsNewAsync(db,leader,specialist,ct))
            throw new InvalidOperationException("Organization member cannot admit new tasks.");
        db.AgentTasks.Add(r);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return t;
    }

    public async Task<RacAgentTask?> ClaimAsync(string specialist,CancellationToken ct)
    {
        if (!RacOrganization.Specialists.Any(x=>x.Id==specialist)) throw new ArgumentException("Unknown specialist.");
        // SQL Server 1205 selects a transaction victim and rolls it back.
        // Retry only that known transient condition, with a fresh context.
        for(int attempt=0;;attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try { return await ClaimOnceAsync(specialist,ct); }
            catch(Exception ex) when(attempt<4 && IsDeadlock(ex))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50*(1<<attempt)+Random.Shared.Next(50)),ct);
            }
        }
    }

    private async Task<RacAgentTask?> ClaimOnceAsync(string specialist,CancellationToken ct)
    {
        await using var db=await CreateContextAsync(ct);
        await using var historyTx=recordLifecycleHistory
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct):null;
        var r=await TasksForTransition(db).Where(x=>x.Specialist==specialist && x.Status=="Pending")
            .OrderBy(x=>x.UpdatedUtc).ThenBy(x=>x.Id).FirstOrDefaultAsync(ct);
        if(r is null) return null;
        var before=Map(r);
        var t=RacTaskLifecycle.Start(before,specialist,DateTimeOffset.UtcNow);
        await StageHistoryAsync(db,before,t,RacTaskLifecycleHistory.Kind.Claimed,ct);
        Apply(r,t);
        try { await db.SaveChangesAsync(ct); }
        catch(DbUpdateConcurrencyException) { return null; }
        if(historyTx is not null)await historyTx.CommitAsync(ct);
        return t;
    }

    public async Task<bool> RenewAsync(Guid id,string specialist,Guid lease,CancellationToken ct)
    {
        await using var db=await CreateContextAsync(ct);
        var r=await db.AgentTasks.SingleOrDefaultAsync(x=>x.Id==id,ct);
        if(r is null) return false;
        RacAgentTask renewed;
        try { renewed=RacTaskLifecycle.Renew(Map(r),specialist,lease,DateTimeOffset.UtcNow); }
        catch(InvalidOperationException) { return false; }
        Apply(r,renewed);
        try { await db.SaveChangesAsync(ct); return true; }
        catch(DbUpdateConcurrencyException) { return false; }
    }

    public async Task<RacAgentTask> FinishAsync(Guid id,string specialist,Guid lease,bool success,CancellationToken ct)
    {
        await using var db=await CreateContextAsync(ct);
        await using var historyTx=recordLifecycleHistory
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct):null;
        var r=await TasksForTransition(db).SingleAsync(x=>x.Id==id,ct);
        var before=Map(r);
        var t=RacTaskLifecycle.Finish(before,specialist,lease,success,DateTimeOffset.UtcNow);
        await StageHistoryAsync(db,before,t,success?RacTaskLifecycleHistory.Kind.Completed:RacTaskLifecycleHistory.Kind.Failed,ct);
        Apply(r,t);
        await db.SaveChangesAsync(ct);
        if(historyTx is not null)await historyTx.CommitAsync(ct);
        return t;
    }

    public async Task CompleteWithReportAsync(Guid id,string specialist,Guid lease,RacAgentMessage? message,CancellationToken ct)
    {
        for(int attempt=0;;attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try { await CompleteWithReportOnceAsync(id,specialist,lease,message,ct); return; }
            catch(Exception ex) when(attempt<4 && IsDeadlock(ex))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50*(1<<attempt)+Random.Shared.Next(50)),ct);
            }
        }
    }

    private static bool IsDeadlock(Exception ex)
    {
        for(Exception? current=ex;current is not null;current=current.InnerException)
            if(current is Microsoft.Data.SqlClient.SqlException sql && sql.Number==1205) return true;
        return false;
    }

    private async Task CompleteWithReportOnceAsync(Guid id,string specialist,Guid lease,RacAgentMessage? message,CancellationToken ct)
    {
        await using var db=await CreateContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var task=await TasksForTransition(db).SingleAsync(x=>x.Id==id,ct);
        var before=Map(task);
        var finished=RacTaskLifecycle.Finish(before,specialist,lease,true,DateTimeOffset.UtcNow);
        var existing=await db.AgentMessages.Where(x=>x.CorrelationId==id && x.Sender==specialist &&
            x.Recipient==task.Leader && x.Kind=="Report").Take(2).ToListAsync(ct);
        if(existing.Count>1) throw new InvalidOperationException("Multiple task reports.");
        if(message is not null)
        {
            var row=RacAgentMessageStore.Validate(message);
            if(row.CorrelationId!=id || row.Sender!=specialist || row.Recipient!=task.Leader || row.Kind!="Report")
                throw new InvalidOperationException("Report does not match task.");
            if(existing.Count==0) db.AgentMessages.Add(row);
            else if(existing[0].Id!=row.Id || existing[0].Content!=row.Content || existing[0].CreatedUtc!=row.CreatedUtc)
                throw new InvalidOperationException("Conflicting task report.");
        }
        else if(existing.Count!=1) throw new InvalidOperationException("Missing task report.");
        if(specialist=="daniel" && task.Leader=="rebeca" && task.Description=="MARKET_DISCOVERY" && message is not null)
        {
            var evidence=RebecaDanielReportReview.Review(new(id,message.Id,"daniel",message.CreatedUtc,message.Content));
            var now=DateTimeOffset.UtcNow;
            if(evidence.Status=="RESEARCH_ONLY" && evidence.CoverageStatus=="RESEARCH_CANDIDATES_AVAILABLE" &&
                message.CreatedUtc<=now && now-message.CreatedUtc<=TimeSpan.FromMinutes(15))
            {
                var hash=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("GABRIEL:DISCOVERY:V1:"+id.ToString("N")));
                var linkedId=new Guid(hash.AsSpan(0,16));
                var description="QUANTITATIVE_RESEARCH:"+id.ToString("N");
                var linked=await db.AgentTasks.SingleOrDefaultAsync(x=>x.Id==linkedId,ct);
                if(linked is null)
                {
                    // The current task and report still complete when the
                    // downstream member is draining; do not enqueue NEW work.
                    if(await RacOrganizationTaskAdmission.AllowsNewAsync(db,"rebeca","gabriel",ct))
                        db.AgentTasks.Add(new RacAgentTaskRecord {Id=linkedId,Leader="rebeca",Specialist="gabriel",Description=description,Status="Pending",UpdatedUtc=now});
                }
                else if(linked.Leader!="rebeca" || linked.Specialist!="gabriel" || linked.Description!=description)
                    throw new InvalidOperationException("Conflicting linked research task.");
            }
        }
        await StageHistoryAsync(db,before,finished,RacTaskLifecycleHistory.Kind.Completed,ct);
        Apply(task,finished);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<int> RecoverExpiredAsync(CancellationToken ct)
    {
        var now=DateTimeOffset.UtcNow;
        await using var db=await CreateContextAsync(ct);
        await using var historyTx=recordLifecycleHistory
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct):null;
        var rows=await TasksForTransition(db).Where(x=>x.Status=="Running" && x.LeaseUntilUtc<=now)
            .OrderBy(x=>x.LeaseUntilUtc).Take(100).ToListAsync(ct);
        int count=0;
        foreach(var r in rows)
        {
            var before=Map(r);
            var recovered=RacTaskLifecycle.RecoverExpired(before,now);
            var historyRow=await StageHistoryAsync(db,before,recovered,RacTaskLifecycleHistory.Kind.LeaseExpired,ct);
            Apply(r,recovered);
            try { await db.SaveChangesAsync(ct); count++; }
            catch(DbUpdateConcurrencyException)
            {
                db.Entry(r).State=EntityState.Detached;
                if(historyRow is not null)db.Entry(historyRow).State=EntityState.Detached;
            }
        }
        if(historyTx is not null)await historyTx.CommitAsync(ct);
        return count;
    }
}
