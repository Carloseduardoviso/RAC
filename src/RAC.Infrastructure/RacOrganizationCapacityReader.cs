using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Advisory snapshot only. Cost and demand evidence are supplied by caller.
public sealed class RacOrganizationCapacityReader(IDbContextFactory<RacDbContext> factory)
{
    internal sealed record ScopedPlan(RacOrganizationCapacityPolicy.Recommendation Recommendation,
        IReadOnlyList<RacOrganizationDemand.Gap> Gaps);

    public async Task<RacOrganizationCapacityPolicy.Recommendation> EvaluateAsync(
        RacOrganizationCapacityPolicy.Limits limits,RacOrganizationCapacityPolicy.Snapshot evidence,
        DateTimeOffset now,long requestedBudget,CancellationToken ct,bool requirePersistedBudget=false)
        =>(await EvaluateCoreAsync(limits,evidence,now,requestedBudget,ct,requirePersistedBudget,null)).Recommendation;

    internal Task<ScopedPlan> EvaluateScopedAsync(RacOrganizationCapacityPolicy.Limits limits,
        RacOrganizationCapacityPolicy.Snapshot evidence,DateTimeOffset now,long requestedBudget,int capacityPerSpecialist,CancellationToken ct)
    {
        if(capacityPerSpecialist<=0)throw new ArgumentOutOfRangeException(nameof(capacityPerSpecialist));
        return EvaluateCoreAsync(limits,evidence,now,requestedBudget,ct,true,capacityPerSpecialist);
    }

    private async Task<ScopedPlan> EvaluateCoreAsync(RacOrganizationCapacityPolicy.Limits limits,
        RacOrganizationCapacityPolicy.Snapshot evidence,DateTimeOffset now,long requestedBudget,CancellationToken ct,
        bool requirePersistedBudget,int? capacityPerSpecialist)
    {
        IReadOnlyList<RacOrganizationDemand.Gap> eligible=[];
        ArgumentNullException.ThrowIfNull(evidence);
        if(evidence.UsedAndReservedUnits<0) throw new ArgumentException("Invalid declared compute usage.");
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Shared', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Provisioning lock unavailable', 1;",ct);
        if(requirePersistedBudget)
        {
            var approved=await db.OrganizationComputeBudgets.AsNoTracking().Where(x=>x.Id==1)
                .Select(x=>(long?)x.ApprovedUnits).SingleOrDefaultAsync(ct);
            if(approved is null) return new(new(0,"BUDGET_NOT_CONFIGURED",true,false),[]);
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
            if(temporal is null) return new(new(0,"EVALUATION_POLICY_NOT_CONFIGURED",true,false),[]);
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
            // Unscoped calls cannot claim scoped sustained evidence. The strict
            // hiring consumer supplies the same capacity assumption used by
            // the collector; eligible gaps are current AND sustained in this
            // one serializable snapshot, not a later independent read.
            // Preserve budget-increase and cooldown precedence: neither needs a
            // current demand read. The existing policy still validates inputs.
            if(capacityPerSpecialist is int capacity&&requestedBudget<=limits.ApprovedUnits&&
                (!evidence.LastChange.HasValue||now-evidence.LastChange.Value>=limits.MinimumInterval))
            {
                var scopes=await RacOrganizationSustainedDemand.ReadScopesAsync(db,capacity,temporal,now,
                    lastProvisioning,limits.MinimumInterval,limits.RequiredConsecutiveGaps,ct);
                if(scopes.Count>0)
                {
                    var current=await RacOrganizationDemandReader.ReadWithinTransactionAsync(db,capacity,ct);
                    eligible=current.Where(x=>scopes.Contains((x.Role,x.Asset))).ToArray();
                }
            }
            evidence=evidence with {ConsecutiveGaps=eligible.Count>0?limits.RequiredConsecutiveGaps:0};
        }
        var amounts=await db.OrganizationComputeReservations.AsNoTracking().Select(x=>x.Units).ToListAsync(ct);
        var reserved=amounts.Sum(x=>(decimal)x);
        if(reserved>long.MaxValue) throw new InvalidOperationException("Persisted reservations exceed representable capacity.");
        var states = await db.OrganizationMembers.AsNoTracking()
            .Select(x => x.State).ToListAsync(ct);
        // Unknown states consume capacity conservatively.
        var pending = states.Count(x => x == "PENDING_HOMOLOGATION");
        var active = states.Count - pending;
        var recommendation=RacOrganizationCapacityPolicy.Evaluate(limits,
            evidence with { ActiveAgents = active, PendingAgents = pending, UsedAndReservedUnits = Math.Max(evidence.UsedAndReservedUnits,(long)reserved) },
            now, requestedBudget);
        if(requirePersistedBudget&&recommendation.CandidateCount>0)
        {
            var count=(int)Math.Min(recommendation.CandidateCount,eligible.Sum(x=>x.MissingAgents));
            recommendation=recommendation with {CandidateCount=count,Reason=count==0?"NO_AVAILABLE_CAPACITY":recommendation.Reason};
        }
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return new(recommendation,eligible);
    }
}
