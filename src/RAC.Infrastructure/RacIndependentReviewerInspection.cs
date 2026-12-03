using Microsoft.EntityFrameworkCore;
using RAC.Application;
namespace RAC.Infrastructure;

// Read-only screening against the current organization and source.
public sealed class RacIndependentReviewerInspection(IDbContextFactory<RacDbContext> factory)
{
    public async Task<RacIndependentReviewerScreening.Result?> InspectAsync(Guid memoryId,string authenticatedAgentId,string evidenceId,RacIndependentReviewerScreening.Declaration declaration,CancellationToken ct)
    {
        var resolver=new RacCollectiveReviewBinding(factory);
        var before=await resolver.ResolveAsync(memoryId,authenticatedAgentId,evidenceId,ct);
        if(before is null) return null;
        await using var db=await factory.CreateDbContextAsync(ct);
        var members=await db.OrganizationMembers.AsNoTracking().Select(x=>x.Id).ToListAsync(ct);
        var result=RacIndependentReviewerScreening.Inspect(declaration,before.ContentSha256,members);
        var after=await resolver.ResolveAsync(memoryId,authenticatedAgentId,evidenceId,ct);
        return before==after ? result : null;
    }
}
