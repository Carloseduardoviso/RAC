using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

// Explicit research diagnostic. No database writes or authorization decisions.
internal sealed class RacCollectiveEvidenceReplayInspection(
    IDbContextFactory<RacDbContext> factory,RacCollectivePublicReplay replay)
{
    internal static async Task<RacCollectiveEvidenceClassification.Classification> InspectPublicAsync(
        IDbContextFactory<RacDbContext> factory,Guid memoryId,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var http=RacResearchHttpTransport.CreateClient();
        return await new RacCollectiveEvidenceReplayInspection(factory,
            new RacCollectivePublicReplay(new GabrielPublicArchiveClient(http))).InspectAsync(memoryId,ct);
    }

    internal async Task<RacCollectiveEvidenceClassification.Classification> InspectAsync(
        Guid memoryId,CancellationToken ct,string? expectedFingerprint=null)
    {
        ct.ThrowIfCancellationRequested();
        if(memoryId==Guid.Empty)
            return RacCollectiveEvidenceClassification.Describe(new(false,false,false,false,false));
        ResearchQuantitativeExecutionRecord? execution=null;
        bool exists;
        await using(var db=await factory.CreateDbContextAsync(ct))
        {
            await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            var memory=await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memoryId,ct);
            var origin=await RacCollectiveMemoryProvenanceReader.ReadWithinTransactionAsync(db,memory,ct);
            exists=origin is not null;
            if(exists && memory?.ExecutionId is string executionId)
            {
                execution=await db.ResearchQuantitativeExecutions.AsNoTracking()
                    .SingleOrDefaultAsync(x=>x.ExecutionId==executionId,ct);
                if(execution?.ExecutionId!=executionId) execution=null;
                if(expectedFingerprint is not null && (execution is null || RacCollectiveReviewBinding.Fingerprint(memory,execution)!=expectedFingerprint))
                    return RacCollectiveEvidenceClassification.Describe(new(false,false,false,false,false));
            }
            await tx.CommitAsync(ct);
        }
        // Network and replay run outside the SQL transaction, against the captured record.
        var reproduced=execution is not null && await replay.VerifyAsync(execution,ct);
        ct.ThrowIfCancellationRequested();
        return RacCollectiveEvidenceClassification.Describe(
            new(exists,reproduced,reproduced,false,false));
    }
}
