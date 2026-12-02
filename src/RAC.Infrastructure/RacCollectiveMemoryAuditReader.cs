using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Consistent read-only snapshot; recorded reviews are not authenticated approvals.
internal sealed class RacCollectiveMemoryAuditReader(IDbContextFactory<RacDbContext> factory)
{
    internal sealed record Snapshot(RacCollectiveMemoryProvenanceReader.Origin Origin,
        RacCollectiveMemoryHistoryReader.History History);

    internal async Task<Snapshot?> ReadAsync(Guid memoryId,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(memoryId==Guid.Empty) return null;
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var memory=await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memoryId,ct);
        if(memory is null) return null;
        RacCollectiveMemoryProvenanceReader.Origin? origin=null;
        if(memory.KnowledgeId is long knowledgeId && memory.ExecutionId is null)
        {
            var source=await db.ResearchKnowledge.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==knowledgeId,ct);
            if(source is not null)
                origin=new(memory.Id,memory.RegisteredBy,memory.CreatedUtc,"KNOWLEDGE",
                    source.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),source.ExtractedUtc,source.Doi,null,null);
        }
        else if(memory.KnowledgeId is null && memory.ExecutionId is string executionId)
        {
            var source=await db.ResearchQuantitativeExecutions.AsNoTracking().SingleOrDefaultAsync(x=>x.ExecutionId==executionId,ct);
            if(source is not null && source.ExecutionId==executionId)
                origin=new(memory.Id,memory.RegisteredBy,memory.CreatedUtc,"QUANTITATIVE_EXECUTION",
                    source.ExecutionId,source.RecordedUtc,null,source.SourceSha256,source.EngineVersion);
        }
        if(origin is null) return null;
        var entries=await db.CollectiveMemoryReviews.AsNoTracking()
            .Where(x=>x.MemoryId==memoryId)
            .OrderBy(x=>x.RecordedUtc).ThenBy(x=>x.ReviewerId)
            .Select(x=>new RacCollectiveMemoryHistoryReader.ReviewEntry(x.ReviewerId,x.EvidenceId,x.Approved,x.RecordedUtc))
            .ToListAsync(ct);
        var state=RacCollectiveMemoryReview.Evaluate(memoryId,entries.Select(x=>
            new RacCollectiveMemoryReview.Review(memoryId,x.ReviewerId,x.EvidenceId,x.Approved))).State;
        var history=new RacCollectiveMemoryHistoryReader.History(memory.Id,memory.RegisteredBy,
            memory.CreatedUtc,entries.AsReadOnly(),state);
        await tx.CommitAsync(ct);
        return new(origin,history);
    }
}
