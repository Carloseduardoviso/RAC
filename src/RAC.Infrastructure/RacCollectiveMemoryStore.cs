using Microsoft.EntityFrameworkCore;
using RAC.Domain;

namespace RAC.Infrastructure;

// Internal registration only. Caller authentication must precede external exposure.
public sealed class RacCollectiveMemoryStore(IDbContextFactory<RacDbContext> factory)
{
    public async Task<Guid> RegisterAsync(string registeredBy,long? knowledgeId,string? executionId,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(registeredBy)||registeredBy.Length>80||
            (knowledgeId.HasValue == (executionId is not null))||
            (knowledgeId.HasValue && knowledgeId.Value<=0)||
            (executionId is not null && (string.IsNullOrWhiteSpace(executionId)||executionId.Length>64)))
            throw new ArgumentException("Invalid collective memory reference.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_COLLECTIVE_MEMORY', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Collective memory lock unavailable', 1;",ct);
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==registeredBy,ct);
        if(member is null || member.Id!=registeredBy || member.State!="REGISTERED")
            throw new ArgumentException("Unknown or inactive member.");
        if(knowledgeId.HasValue && !await db.ResearchKnowledge.AnyAsync(x=>x.Id==knowledgeId.Value,ct))
            throw new ArgumentException("Unknown knowledge source.");
        if(executionId is not null)
        {
            var source=await db.ResearchQuantitativeExecutions.AsNoTracking().SingleOrDefaultAsync(x=>x.ExecutionId==executionId,ct);
            if(source is null || source.ExecutionId!=executionId) throw new ArgumentException("Unknown execution source.");
        }
        var existing=await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x=>
            knowledgeId.HasValue ? x.KnowledgeId==knowledgeId : x.ExecutionId==executionId,ct);
        if(existing is not null)
        {
            await tx.CommitAsync(ct);
            return existing.Id;
        }
        var record=new RacCollectiveMemoryRecord{Id=Guid.NewGuid(),RegisteredBy=registeredBy,
            KnowledgeId=knowledgeId,ExecutionId=executionId,CreatedUtc=DateTimeOffset.UtcNow};
        db.CollectiveMemory.Add(record);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return record.Id;
    }
}
