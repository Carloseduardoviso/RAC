using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

// Internal leadership review queue, not an authenticated external endpoint.
public sealed class RacCollectiveMemoryReader(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Entry(Guid Id,string RegisteredBy,long? KnowledgeId,string? ExecutionId,DateTimeOffset CreatedUtc);
    internal Task<IReadOnlyList<Entry>> ReadForReviewAsync(string memberId,int limit,CancellationToken ct)
        => ReadCoreAsync(memberId,limit,"REGISTERED",ct);
    public Task<IReadOnlyList<Entry>> ReadForActiveReviewAsync(string memberId,int limit,CancellationToken ct)
        => ReadCoreAsync(memberId,limit,"ACTIVE",ct);
    private async Task<IReadOnlyList<Entry>> ReadCoreAsync(string memberId,int limit,string requiredState,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(memberId)||memberId.Length>80||limit is <1 or >500)
            throw new ArgumentException("Invalid collective memory query.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memberId,ct);
        if(member is null || member.Id!=memberId || member.State!=requiredState ||
            !((member.Id=="ana" && member.Role=="COORDINATION") ||
              (member.Id=="rebeca" && member.Role=="RESEARCH") ||
              (member.Id=="carlos" && member.Role=="RISK")))
            throw new UnauthorizedAccessException("Leadership review access required.");
        var entries=await db.CollectiveMemory.AsNoTracking()
            .OrderByDescending(x=>x.CreatedUtc).ThenBy(x=>x.Id).Take(limit)
            .Select(x=>new Entry(x.Id,x.RegisteredBy,x.KnowledgeId,x.ExecutionId,x.CreatedUtc))
            .ToListAsync(ct);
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
