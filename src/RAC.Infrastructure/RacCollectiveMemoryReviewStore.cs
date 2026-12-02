using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

// Internal evidence recording; caller authentication and evidence verification remain required.
internal sealed class RacCollectiveMemoryReviewStore(IDbContextFactory<RacDbContext> factory)
{
    public async Task<RacCollectiveMemoryReview.Decision> RecordAsync(RacCollectiveMemoryReview.Review review,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(review);
        if(RacCollectiveMemoryReview.Evaluate(review.MemoryId,[review]).State=="INVALID_REVIEW")
            throw new ArgumentException("Invalid review.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_COLLECTIVE_MEMORY', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Collective memory lock unavailable', 1;",ct);
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==review.ReviewerId,ct);
        var role=review.ReviewerId switch {"ana"=>"COORDINATION","rebeca"=>"RESEARCH","carlos"=>"RISK",_=>""};
        if(member is null || member.Id!=review.ReviewerId || member.State!="REGISTERED" || member.Role!=role)
            throw new UnauthorizedAccessException("Leadership review required.");
        if(!await db.CollectiveMemory.AnyAsync(x=>x.Id==review.MemoryId,ct))
            throw new ArgumentException("Unknown memory.");
        var rows=await db.CollectiveMemoryReviews.Where(x=>x.MemoryId==review.MemoryId).ToListAsync(ct);
        var existing=rows.SingleOrDefault(x=>x.ReviewerId==review.ReviewerId);
        if(existing is not null)
        {
            if(existing.EvidenceId!=review.EvidenceId || existing.Approved!=review.Approved)
                throw new InvalidOperationException("Recorded review cannot be replaced.");
        }
        else
        {
            var row=new RacCollectiveMemoryReviewRecord{MemoryId=review.MemoryId,ReviewerId=review.ReviewerId,
                EvidenceId=review.EvidenceId,Approved=review.Approved,RecordedUtc=DateTimeOffset.UtcNow};
            db.CollectiveMemoryReviews.Add(row);
            rows.Add(row);
            await db.SaveChangesAsync(ct);
        }
        var decision=RacCollectiveMemoryReview.Evaluate(review.MemoryId,rows.Select(x=>
            new RacCollectiveMemoryReview.Review(x.MemoryId,x.ReviewerId,x.EvidenceId,x.Approved)));
        await tx.CommitAsync(ct);
        return decision;
    }
}
