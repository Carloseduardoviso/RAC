using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

/// <summary>
/// Reuses the existing serializable leadership demand reader (validated
/// hierarchy and Pending/Running routes). Outstanding tasks are queue pressure,
/// not actual cost; active count follows the capacity policy's conservative
/// non-pending-member count, not the number of running executors.
/// </summary>
public sealed class RacOrganizationQueueResourceSource(IDbContextFactory<RacDbContext> factory,
    TimeProvider? clock = null) : IRacQueueResourceSource
{
    public async Task<RacResourceQueueReading> ReadAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var observed = (clock ?? TimeProvider.System).GetUtcNow().ToUniversalTime();
        var demand = await new RacOrganizationLeadershipDemandReader(factory)
            .ReadAsync(10000, int.MaxValue, ct);
        var root = demand.Leaders.Single(x => x.LeaderId == "ana");
        // Every validated member but root Ana occurs in exactly one direct
        // report group, so aggregate all groups and count root once.
        var total = demand.Leaders.Sum(x => x.AssignedMembers) + 1;
        var pending = demand.Leaders.Sum(x => x.PendingHomologationMembers) +
            (root.State == "PENDING_HOMOLOGATION" ? 1 : 0);
        var outstanding = demand.Leaders.Sum(x => (decimal)x.OutstandingTasks);
        if (total > 10000 || pending < 0 || pending > total || outstanding < 0 || outstanding > int.MaxValue)
            throw new InvalidOperationException("Resource queue evidence capacity exceeded.");
        return new(observed, (int)outstanding, total-pending, pending, demand.EvidenceSha256);
    }
}
