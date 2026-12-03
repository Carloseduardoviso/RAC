using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

// Internal read-only projection. Caller authorization is required before external exposure.
public sealed class RacIndividualMemoryReader(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Snapshot(string MemberId,IReadOnlyList<Entry> Messages,IReadOnlyList<TaskEntry> Tasks);

    public Task<Snapshot> ReadSnapshotAsync(string memberId,int limit,CancellationToken ct)
        => ReadSnapshotCoreAsync(memberId,limit,null,ct);

    // Internal only: executor access requires an ACTIVE member with its expected leadership role.
    internal Task<Snapshot> ReadActiveExecutorSnapshotAsync(string memberId,string expectedRole,int limit,CancellationToken ct)
        => ReadSnapshotCoreAsync(memberId,limit,expectedRole,ct);

    private async Task<Snapshot> ReadSnapshotCoreAsync(string memberId,int limit,string? expectedRole,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(string.IsNullOrWhiteSpace(memberId)||memberId.Length>80||limit is <1 or >500)
            throw new ArgumentException("Invalid memory query.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memberId,ct);
        if(member is null || member.Id!=memberId) throw new ArgumentException("Unknown member.");
        if(expectedRole is not null && (member.State!="ACTIVE" || member.Role!=expectedRole))
            throw new UnauthorizedAccessException("Executor member is not active with its expected role.");
        var messages=await db.AgentMessages.AsNoTracking()
            .Where(x=>x.Sender==memberId||x.Recipient==memberId)
            .OrderByDescending(x=>x.CreatedUtc).ThenBy(x=>x.Id).Take(limit)
            .Select(x=>new Entry(x.Id,x.CorrelationId,x.Sender,x.Recipient,x.Kind,x.CreatedUtc)).ToListAsync(ct);
        var tasks=await db.AgentTasks.AsNoTracking()
            .Where(x=>x.Leader==memberId||x.Specialist==memberId)
            .OrderByDescending(x=>x.UpdatedUtc).ThenBy(x=>x.Id).Take(limit)
            .Select(x=>new TaskEntry(x.Id,x.Leader,x.Specialist,x.Status,x.Attempts,x.UpdatedUtc)).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return new Snapshot(member.Id,messages.AsReadOnly(),tasks.AsReadOnly());
    }

    public sealed record Entry(Guid Id,Guid CorrelationId,string Sender,string Recipient,
        string Kind,DateTimeOffset CreatedUtc);
    public async Task<IReadOnlyList<Entry>> ReadAsync(string memberId,int limit,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(memberId)||memberId.Length>80||limit is <1 or >500)
            throw new ArgumentException("Invalid memory query.");
        await using var db=await factory.CreateDbContextAsync(ct);
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memberId,ct);
        if(member is null || member.Id!=memberId) throw new ArgumentException("Unknown member.");
        return await db.AgentMessages.AsNoTracking()
            .Where(x=>x.Sender==memberId||x.Recipient==memberId)
            .OrderByDescending(x=>x.CreatedUtc).ThenBy(x=>x.Id).Take(limit)
            .Select(x=>new Entry(x.Id,x.CorrelationId,x.Sender,x.Recipient,x.Kind,x.CreatedUtc))
            .ToListAsync(ct);
    }

    public sealed record TaskEntry(Guid Id,string Leader,string Specialist,string Status,int Attempts,DateTimeOffset UpdatedUtc);
    public async Task<IReadOnlyList<TaskEntry>> ReadTasksAsync(string memberId,int limit,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(memberId)||memberId.Length>80||limit is <1 or >500)
            throw new ArgumentException("Invalid memory query.");
        await using var db=await factory.CreateDbContextAsync(ct);
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memberId,ct);
        if(member is null || member.Id!=memberId) throw new ArgumentException("Unknown member.");
        return await db.AgentTasks.AsNoTracking()
            .Where(x=>x.Leader==memberId||x.Specialist==memberId)
            .OrderByDescending(x=>x.UpdatedUtc).ThenBy(x=>x.Id).Take(limit)
            .Select(x=>new TaskEntry(x.Id,x.Leader,x.Specialist,x.Status,x.Attempts,x.UpdatedUtc))
            .ToListAsync(ct);
    }
}