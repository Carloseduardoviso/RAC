using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Pre-review recommendations only. Persistence requires a separate approved workflow.
public sealed class RacOrganizationHiringReader(IDbContextFactory<RacDbContext> factory)
{
    // Advisory only: capacity evidence remains caller supplied.
    public async Task<IReadOnlyList<RacOrganizationHiringPolicy.Recommendation>> EvaluateWithinBudgetAsync(
        Guid evaluationId,int capacityPerSpecialist,int proposalBudget,
        RacOrganizationCapacityPolicy.Limits limits,RacOrganizationCapacityPolicy.Snapshot evidence,
        DateTimeOffset now,long requestedBudget,CancellationToken ct)
    {
        if(proposalBudget<0 || proposalBudget>1000) throw new ArgumentOutOfRangeException(nameof(proposalBudget));
        var capacity=await new RacOrganizationCapacityReader(factory)
            .EvaluateAsync(limits,evidence,now,requestedBudget,ct,true);
        if(capacity.CandidateCount<=0 || proposalBudget==0)
            return Array.Empty<RacOrganizationHiringPolicy.Recommendation>();
        // Re-read gaps before planning. This is advisory, not an approval to register.
        return await EvaluateAsync(evaluationId,capacityPerSpecialist,
            Math.Min(proposalBudget,capacity.CandidateCount),ct);
    }

    public async Task<IReadOnlyList<RacOrganizationHiringPolicy.Recommendation>> EvaluateAsync(
        Guid evaluationId,int capacityPerSpecialist,int proposalBudget,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Provisioning lock unavailable', 1;",ct);
        var gaps=await RacOrganizationDemandReader.ReadWithinTransactionAsync(db,capacityPerSpecialist,ct);
        var recommendations=RacOrganizationHiringPolicy.Plan(gaps,evaluationId,proposalBudget);
        await tx.CommitAsync(ct);
        return recommendations;
    }
}