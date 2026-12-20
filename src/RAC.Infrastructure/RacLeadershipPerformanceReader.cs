using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Advisory only. Observations remain declared evidence, not authenticated decisions.
public sealed class RacLeadershipPerformanceReader(IDbContextFactory<RacDbContext> factory)
{
    public async Task<RacLeadershipPerformance.Assessment> EvaluateAsync(
        RacLeadershipPerformance.Observation observation, DateOnly asOf, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(observation);
        await using var db = await factory.CreateDbContextAsync(ct);
        var member = await db.OrganizationMembers.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == observation.MemberId, ct);
        if (member is null || member.Id != observation.MemberId || member.State != "REGISTERED")
            throw new InvalidOperationException("Unknown or unavailable member.");
        return RacLeadershipPerformance.Evaluate(observation, asOf, member.Essential);
    }
}
