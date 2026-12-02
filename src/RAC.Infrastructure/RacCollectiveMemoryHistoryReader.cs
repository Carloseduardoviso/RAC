using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Read-only internal audit. Recorded decisions do not establish authenticated approval.
internal sealed class RacCollectiveMemoryHistoryReader(IDbContextFactory<RacDbContext> factory)
{
    internal sealed record ReviewEntry(string ReviewerId,string EvidenceId,bool Approved,DateTimeOffset RecordedUtc);
    internal sealed record History(Guid MemoryId,string RegisteredBy,DateTimeOffset CreatedUtc,
        IReadOnlyList<ReviewEntry> Reviews,string RecordedState);

    internal async Task<History?> ReadAsync(Guid memoryId,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(memoryId==Guid.Empty) return null;
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var memory=await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memoryId,ct);
        if(memory is null) return null;
        var entries=await db.CollectiveMemoryReviews.AsNoTracking()
            .Where(x=>x.MemoryId==memoryId)
            .OrderBy(x=>x.RecordedUtc).ThenBy(x=>x.ReviewerId)
            .Select(x=>new ReviewEntry(x.ReviewerId,x.EvidenceId,x.Approved,x.RecordedUtc))
            .ToListAsync(ct);
        var state=RacCollectiveMemoryReview.Evaluate(memoryId,entries.Select(x=>
            new RacCollectiveMemoryReview.Review(memoryId,x.ReviewerId,x.EvidenceId,x.Approved))).State;
        await tx.CommitAsync(ct);
        return new History(memory.Id,memory.RegisteredBy,memory.CreatedUtc,entries.AsReadOnly(),state);
    }
}
