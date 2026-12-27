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
        var scoped=await new RacOrganizationCapacityReader(factory)
            .EvaluateScopedAsync(limits,evidence,now,requestedBudget,capacityPerSpecialist,ct);
        if(scoped.Recommendation.CandidateCount<=0 || proposalBudget==0)
            return Array.Empty<RacOrganizationHiringPolicy.Recommendation>();
        // The scoped reader returns gaps and the capacity ceiling from the
        // very same read snapshot. No post-transaction current-gap substitution.
        return RacOrganizationHiringPolicy.Plan(scoped.Gaps,evaluationId,
            Math.Min(proposalBudget,scoped.Recommendation.CandidateCount));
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