using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Advisory snapshot only. Cost and demand evidence are supplied by caller.
public sealed class RacOrganizationCapacityReader(IDbContextFactory<RacDbContext> factory)
{
    public async Task<RacOrganizationCapacityPolicy.Recommendation> EvaluateAsync(
        RacOrganizationCapacityPolicy.Limits limits,
        RacOrganizationCapacityPolicy.Snapshot evidence,
        DateTimeOffset now, long requestedBudget, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        await using var db = await factory.CreateDbContextAsync(ct);
        var states = await db.OrganizationMembers.AsNoTracking()
            .Select(x => x.State).ToListAsync(ct);
        // Unknown states consume capacity conservatively.
        var pending = states.Count(x => x == "PENDING_HOMOLOGATION");
        var active = states.Count - pending;
        return RacOrganizationCapacityPolicy.Evaluate(limits,
            evidence with { ActiveAgents = active, PendingAgents = pending },
            now, requestedBudget);
    }
}
