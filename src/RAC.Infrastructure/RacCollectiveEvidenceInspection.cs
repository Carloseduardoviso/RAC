using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Local research diagnostics only. No network access, permissions or review authentication.
internal sealed class RacCollectiveEvidenceInspection(IDbContextFactory<RacDbContext> factory)
{
    internal sealed record Inspection(
        RacCollectiveEvidenceClassification.Classification Classification,
        string SourceType,string StructuralStatus);

    internal async Task<Inspection> InspectAsync(Guid memoryId,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var missing=new Inspection(RacCollectiveEvidenceClassification.Describe(
            new(false,false,false,false,false)),"UNKNOWN","NOT_ESTABLISHED");
        if(memoryId==Guid.Empty) return missing;
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var memory=await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memoryId,ct);
        if(memory is null) return missing;
        var origin=await RacCollectiveMemoryProvenanceReader.ReadWithinTransactionAsync(db,memory,ct);
        if(origin is null) return missing;
        var structural="NOT_ESTABLISHED";
        if(memory.ExecutionId is string executionId)
        {
            var execution=await db.ResearchQuantitativeExecutions.AsNoTracking()
                .SingleOrDefaultAsync(x=>x.ExecutionId==executionId,ct);
            structural=execution is not null && execution.ExecutionId==executionId &&
                RacCollectiveQuantitativeResult.Verify(execution)
                ?"STRUCTURE_VALID":"STRUCTURE_INVALID";
        }
        // Structural checks alone cannot establish archive integrity or replay.
        var classification=RacCollectiveEvidenceClassification.Describe(new(true,false,false,false,false));
        await tx.CommitAsync(ct);
        return new(classification,origin.SourceType,structural);
    }
}
