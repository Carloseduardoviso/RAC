using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

// Internal leadership review queue, not an authenticated external endpoint.
public sealed class RacCollectiveMemoryReader(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Entry(Guid Id,string RegisteredBy,long? KnowledgeId,string? ExecutionId,DateTimeOffset CreatedUtc);
    internal Task<IReadOnlyList<Entry>> ReadForReviewAsync(string memberId,int limit,CancellationToken ct)
        => ReadCoreAsync(memberId,limit,"REGISTERED",null,null,ct);

    public Task<IReadOnlyList<Entry>> ReadForActiveReviewAsync(string memberId,string role,Guid credentialId,int limit,CancellationToken ct)
    {
        if(credentialId==Guid.Empty||!RacAgentMemoryCredentialFence.IsLeadership(memberId,role))
            throw new UnauthorizedAccessException("Active leadership review required.");
        return ReadCoreAsync(memberId,limit,"ACTIVE",role,credentialId,ct);
    }

    private async Task<IReadOnlyList<Entry>> ReadCoreAsync(string memberId,int limit,string requiredState,
        string? expectedRole,Guid? credentialId,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(string.IsNullOrWhiteSpace(memberId)||memberId.Length>80||limit is <1 or >500)
            throw new ArgumentException("Invalid collective memory query.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memberId,ct);
        if(member is null||member.Id!=memberId||member.State!=requiredState||!RacAgentMemoryCredentialFence.IsLeadership(member.Id,member.Role)||
            (expectedRole is not null&&member.Role!=expectedRole))
            throw new UnauthorizedAccessException("Leadership review access required.");
        if(credentialId is Guid before)
            await RacAgentMemoryCredentialFence.RequireAsync(db,memberId,member.Role,before,ct);
        var entries=await db.CollectiveMemory.AsNoTracking()
            .OrderByDescending(x=>x.CreatedUtc).ThenBy(x=>x.Id).Take(limit)
            .Select(x=>new Entry(x.Id,x.RegisteredBy,x.KnowledgeId,x.ExecutionId,x.CreatedUtc))
            .ToListAsync(ct);
        if(credentialId is Guid after)
            await RacAgentMemoryCredentialFence.RequireAsync(db,memberId,member.Role,after,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return entries;
    }

    public async Task EnsureActiveReviewerAsync(string memberId,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memberId,ct);
        if(member is null || member.Id!=memberId || member.State!="ACTIVE" ||
            (member.Id,member.Role) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK")))
            throw new UnauthorizedAccessException("Active leadership review required.");
    }
}
