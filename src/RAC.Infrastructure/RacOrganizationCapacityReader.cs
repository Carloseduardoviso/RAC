using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Advisory snapshot only. Cost and demand evidence are supplied by caller.
public sealed class RacOrganizationCapacityReader(IDbContextFactory<RacDbContext> factory)
{
    public async Task<RacOrganizationCapacityPolicy.Recommendation> EvaluateAsync(
        RacOrganizationCapacityPolicy.Limits limits,
        RacOrganizationCapacityPolicy.Snapshot evidence,
        DateTimeOffset now, long requestedBudget, CancellationToken ct, bool requirePersistedBudget=false)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if(evidence.UsedAndReservedUnits<0) throw new ArgumentException("Invalid declared compute usage.");
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Shared', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Provisioning lock unavailable', 1;",ct);
        if(requirePersistedBudget)
        {
            var approved=await db.OrganizationComputeBudgets.AsNoTracking().Where(x=>x.Id==1)
                .Select(x=>(long?)x.ApprovedUnits).SingleOrDefaultAsync(ct);
            if(approved is null) return new(0,"BUDGET_NOT_CONFIGURED",true,false);
            limits=limits with { ApprovedUnits=Math.Min(limits.ApprovedUnits,approved.Value) };
        }
        var amounts=await db.OrganizationComputeReservations.AsNoTracking().Select(x=>x.Units).ToListAsync(ct);
        var reserved=amounts.Sum(x=>(decimal)x);
        if(reserved>long.MaxValue) throw new InvalidOperationException("Persisted reservations exceed representable capacity.");
        var states = await db.OrganizationMembers.AsNoTracking()
            .Select(x => x.State).ToListAsync(ct);
        // Unknown states consume capacity conservatively.
        var pending = states.Count(x => x == "PENDING_HOMOLOGATION");
        var active = states.Count - pending;
        return RacOrganizationCapacityPolicy.Evaluate(limits,
            evidence with { ActiveAgents = active, PendingAgents = pending, UsedAndReservedUnits = Math.Max(evidence.UsedAndReservedUnits,(long)reserved) },
            now, requestedBudget);
    }
}
