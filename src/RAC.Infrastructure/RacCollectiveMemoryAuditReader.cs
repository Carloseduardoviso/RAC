using Microsoft.EntityFrameworkCore;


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
        var origin=await RacCollectiveMemoryProvenanceReader.ReadWithinTransactionAsync(db,memory,ct);
        if(origin is null) return null;
        var history=await RacCollectiveMemoryHistoryReader.ReadWithinTransactionAsync(db,memory,ct);
        await tx.CommitAsync(ct);
        return new(origin,history);
    }
}
