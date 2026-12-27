using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RAC.Application;

namespace RAC.Infrastructure;

// Advisory only. Observations remain declared evidence, not authenticated decisions.
public sealed class RacLeadershipPerformanceReader(IDbContextFactory<RacDbContext> factory)
{
    public async Task<RacLeadershipPerformance.Assessment> EvaluateAsync(
        RacLeadershipPerformance.Observation observation, DateOnly asOf, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(observation);
        await using var db = await factory.CreateDbContextAsync(ct);
        var member = await db.OrganizationMembers.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == observation.MemberId, ct);
        if (member is null || member.Id != observation.MemberId || member.State != "REGISTERED")
            throw new InvalidOperationException("Unknown or unavailable member.");
        return RacLeadershipPerformance.Evaluate(observation, asOf, member.Essential);
    }

    // Snapshot of the latest persisted states whose UpdatedUtc is in the
    // selected period. This is not a historical event log or a quality review.
    public sealed record TaskEvidence(string LeaderId,DateTimeOffset FromUtc,DateTimeOffset UntilUtc,
        int TaskCount,int Completed,int CompletedWithReport,int Failed,int Open,string EvidenceSha256)
    {
        public int? AcceptedDeliveries=>null;
        public decimal? ActualComputeCost=>null;
        public bool PromotionAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public async Task<TaskEvidence> ReadTaskEvidenceAsync(string leaderId,DateTimeOffset fromUtc,
        DateTimeOffset untilUtc,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var result=await ReadTaskEvidenceWithinTransactionAsync(db,leaderId,fromUtc,untilUtc,ct);
        await tx.CommitAsync(ct);
        return result;
    }

    // For callers holding a serializable authentication/data snapshot. This
    // cannot be used with an implicit/no transaction or a weaker isolation.
    public static async Task<TaskEvidence> ReadTaskEvidenceWithinTransactionAsync(
        RacDbContext db,string leaderId,DateTimeOffset fromUtc,DateTimeOffset untilUtc,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        if(db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel!=System.Data.IsolationLevel.Serializable)
            throw new InvalidOperationException("Serializable snapshot required.");
        const int maxRows=10000;
        ArgumentException.ThrowIfNullOrWhiteSpace(leaderId);
        if(leaderId!=leaderId.Trim()||leaderId.Length>80||leaderId.Any(char.IsControl))
            throw new ArgumentException("Invalid leader identity.",nameof(leaderId));
        fromUtc=fromUtc.ToUniversalTime();
        untilUtc=untilUtc.ToUniversalTime();
        if(fromUtc>=untilUtc||untilUtc>DateTimeOffset.UtcNow||untilUtc-fromUtc>TimeSpan.FromDays(366))
            throw new ArgumentException("Invalid evidence period.");
        var members=await db.OrganizationMembers.AsNoTracking().OrderBy(x=>x.Id).Take(maxRows+1).ToListAsync(ct);
        if(members.Count>maxRows)throw new InvalidOperationException("Registry evidence capacity exceeded.");
        RacOrganizationHierarchy.Validate(members.Select(x=>new RacOrganization.Agent(x.Id,x.Name,x.Role,x.ReportsTo)));
        var leader=members.SingleOrDefault(x=>x.Id==leaderId);
        var direct=members.Where(x=>x.ReportsTo==leaderId).ToDictionary(x=>x.Id,StringComparer.Ordinal);
        if(leader is null||leader.State is not ("REGISTERED" or "ACTIVE" or "DRAINING")||
            (!RacOrganization.Leaders.Any(x=>x.Id==leaderId)&&direct.Count==0))
            throw new InvalidOperationException("Unknown or unavailable leader.");
        var rows=await db.AgentTasks.AsNoTracking().Where(x=>x.Leader==leaderId&&x.UpdatedUtc>=fromUtc&&x.UpdatedUtc<untilUtc)
            .OrderBy(x=>x.Id).Select(x=>new {x.Id,x.Leader,x.Specialist,x.Status,x.Attempts,x.UpdatedUtc,x.LeaseId,x.LeaseUntilUtc})
            .Take(maxRows+1).ToListAsync(ct);
        if(rows.Count>maxRows)throw new InvalidOperationException("Task evidence capacity exceeded.");
        if(rows.Any(x=>x.Leader!=leaderId||!direct.ContainsKey(x.Specialist)||
            !ValidTaskLifecycle(x.Id,x.Status,x.Attempts,x.UpdatedUtc,x.LeaseId,x.LeaseUntilUtc)))
            throw new InvalidOperationException("Invalid current task attribution or state.");
        var reports=await (from t in db.AgentTasks.AsNoTracking()
            join m in db.AgentMessages.AsNoTracking() on t.Id equals m.CorrelationId
            where t.Leader==leaderId&&t.UpdatedUtc>=fromUtc&&t.UpdatedUtc<untilUtc&&
                t.Status=="Completed"&&m.Kind=="Report"
            orderby m.Id
            select new {m.Id,m.CorrelationId,m.Sender,m.Recipient,m.Kind,m.CreatedUtc})
            .Take(maxRows+1).ToListAsync(ct);
        if(reports.Count>maxRows)throw new InvalidOperationException("Report evidence capacity exceeded.");
        var byId=rows.ToDictionary(x=>x.Id);
        if(reports.Any(x=>!byId.TryGetValue(x.CorrelationId,out var task)||task.Status!="Completed"||
            x.Id==Guid.Empty||x.Sender!=task.Specialist||x.Recipient!=leaderId||x.Kind!="Report"||
            x.CreatedUtc==default||x.CreatedUtc.Offset!=TimeSpan.Zero||x.CreatedUtc>task.UpdatedUtc)||
            reports.GroupBy(x=>x.CorrelationId).Any(x=>x.Count()!=1))
            throw new InvalidOperationException("Ambiguous task report evidence.");
        var json=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {
            Schema="RAC_LEADERSHIP_TASK_EVIDENCE_V1",leaderId,fromUtc,untilUtc,leader.Role,leader.State,leader.Essential,
            Direct=direct.Values.OrderBy(x=>x.Id,StringComparer.Ordinal).Select(x=>new {x.Id,x.Role,x.State}),
            // Preserve V1 digest contract; the private lease is validated, never exported or hashed.
            Tasks=rows.OrderBy(x=>x.Id).Select(x=>new {x.Id,x.Leader,x.Specialist,x.Status,x.Attempts,x.UpdatedUtc}),
            Reports=reports.OrderBy(x=>x.Id)});
        var result=new TaskEvidence(leaderId,fromUtc,untilUtc,rows.Count,rows.Count(x=>x.Status=="Completed"),
            reports.Count,rows.Count(x=>x.Status=="Failed"),rows.Count(x=>x.Status is "Pending" or "Running"),
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(json)));
        return result;
    }

    // Validate the persisted shape produced by RacTaskLifecycle, not whether
    // an expired task has subsequently been recovered. An expired Running
    // remains open until the existing recovery routine changes its state.
    private static bool ValidTaskLifecycle(Guid id,string status,int attempts,DateTimeOffset updatedUtc,
        Guid? leaseId,DateTimeOffset? leaseUntilUtc)
    {
        if(id==Guid.Empty||updatedUtc==default||updatedUtc.Offset!=TimeSpan.Zero||
            attempts<0||attempts>RacTaskLifecycle.MaxAttempts)return false;
        var noLease=leaseId is null&&leaseUntilUtc is null;
        return status switch
        {
            "Pending"=>attempts<RacTaskLifecycle.MaxAttempts&&noLease,
            "Running"=>attempts>0&&leaseId is Guid lease&&lease!=Guid.Empty&&
                leaseUntilUtc is DateTimeOffset until&&until.Offset==TimeSpan.Zero&&until>updatedUtc,
            "Completed" or "Failed"=>attempts>0&&noLease,
            _=>false
        };
    }
}
