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
            var lastProvisioning=await db.OrganizationLifecycle.AsNoTracking()
                .Where(x=>x.Reason=="VIRTUAL_PROVISIONING_PROPOSAL")
                .MaxAsync(x=>(DateTimeOffset?)x.RecordedUtc,ct);
            if(lastProvisioning.HasValue && (!evidence.LastChange.HasValue || lastProvisioning.Value>evidence.LastChange.Value))
                evidence=evidence with { LastChange=lastProvisioning };
            // Owner-authenticated persistent policy is mandatory for strict planning.
            // Caller inputs may tighten, never relax, the approved evaluation cadence.
            var temporal=await db.OrganizationEvaluationPolicies.AsNoTracking()
                .SingleOrDefaultAsync(x=>x.Id==1,ct);
            if(temporal is null) return new(0,"EVALUATION_POLICY_NOT_CONFIGURED",true,false);
            limits=limits with {
                MinimumInterval=limits.MinimumInterval>TimeSpan.FromSeconds(temporal.IntervalSeconds)
                    ?limits.MinimumInterval:TimeSpan.FromSeconds(temporal.IntervalSeconds),
                RequiredConsecutiveGaps=Math.Max(limits.RequiredConsecutiveGaps,temporal.RequiredGaps)
            };
            // Conservative minimums for strict planning; caller may only tighten them.
            limits=limits with {
                MinimumInterval=limits.MinimumInterval<TimeSpan.FromMinutes(1)?TimeSpan.FromMinutes(1):limits.MinimumInterval,
                RequiredConsecutiveGaps=Math.Max(2,limits.RequiredConsecutiveGaps)
            };
            if(limits.MinimumInterval>TimeSpan.FromDays(30) || limits.RequiredConsecutiveGaps>1000)
                throw new ArgumentException("Unsupported evaluation window.");
            // Only recent, sufficiently spaced observations count toward sustained demand.
            var observations=await db.OrganizationDemandEvaluations.AsNoTracking()
                .OrderByDescending(x=>x.RecordedUtc).Take(Math.Clamp(limits.RequiredConsecutiveGaps,2,1000)).ToListAsync(ct);
            var consecutive=0;
            DateTimeOffset? previous=null;
            foreach(var observation in observations)
            {
                if(!observation.HasGap || observation.RecordedUtc>now ||
                    (lastProvisioning.HasValue && observation.RecordedUtc<=lastProvisioning.Value)) break;
                var elapsed=(previous ?? now)-observation.RecordedUtc;
                if(elapsed>limits.MinimumInterval+limits.MinimumInterval ||
                    (previous.HasValue && elapsed<limits.MinimumInterval)) break;
                consecutive++;
                previous=observation.RecordedUtc;
            }
            evidence=evidence with { ConsecutiveGaps=consecutive };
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
