using Microsoft.EntityFrameworkCore;
namespace RAC.Infrastructure;

// Checks the persisted source reference only, not reviewer authenticity or scientific validity.
internal sealed class RacCollectiveMemorySourceVerifier(IDbContextFactory<RacDbContext> factory)
{
    internal async Task<bool> ExistsAsync(Guid memoryId,CancellationToken ct)
    {
        if(memoryId==Guid.Empty) return false;
        await using var db=await factory.CreateDbContextAsync(ct);
        return await db.CollectiveMemory.AsNoTracking().AnyAsync(m=>m.Id==memoryId &&
            ((m.KnowledgeId!=null && m.ExecutionId==null && db.ResearchKnowledge.Any(k=>k.Id==m.KnowledgeId)) ||
             (m.KnowledgeId==null && m.ExecutionId!=null && db.ResearchQuantitativeExecutions.Any(e=>e.ExecutionId==m.ExecutionId))),ct);
    }
}
