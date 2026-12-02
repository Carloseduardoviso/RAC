using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

// Internal audit projection only; does not grant sharing or validate scientific evidence.
internal sealed class RacCollectiveMemoryProvenanceReader(IDbContextFactory<RacDbContext> factory)
{
    internal sealed record Origin(Guid MemoryId,string RegisteredBy,DateTimeOffset RegisteredUtc,
        string SourceType,string SourceId,DateTimeOffset SourceUtc,string? PublicationDoi,
        string? SourceSha256,string? EngineVersion);

    internal async Task<Origin?> ReadAsync(Guid memoryId,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(memoryId==Guid.Empty) return null;
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var memory=await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memoryId,ct);
        var result=await ReadWithinTransactionAsync(db,memory,ct);
        await tx.CommitAsync(ct);
        return result;
    }

    internal static async Task<Origin?> ReadWithinTransactionAsync(RacDbContext db,
        RAC.Domain.RacCollectiveMemoryRecord? memory,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Active transaction required.");
        ct.ThrowIfCancellationRequested();
        Origin? result=null;
        if(memory is not null && memory.KnowledgeId is long knowledgeId && memory.ExecutionId is null)
        {
            var source=await db.ResearchKnowledge.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==knowledgeId,ct);
            if(source is not null)
                result=new(memory.Id,memory.RegisteredBy,memory.CreatedUtc,"KNOWLEDGE",
                    source.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),source.ExtractedUtc,source.Doi,null,null);
        }
        else if(memory is not null && memory.KnowledgeId is null && memory.ExecutionId is string executionId)
        {
            var source=await db.ResearchQuantitativeExecutions.AsNoTracking().SingleOrDefaultAsync(x=>x.ExecutionId==executionId,ct);
            if(source is not null && source.ExecutionId==executionId)
                result=new(memory.Id,memory.RegisteredBy,memory.CreatedUtc,"QUANTITATIVE_EXECUTION",
                    source.ExecutionId,source.RecordedUtc,null,source.SourceSha256,source.EngineVersion);
        }
        return result;
    }
}
