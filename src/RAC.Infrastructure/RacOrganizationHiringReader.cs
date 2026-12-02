using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Pre-review recommendations only. Persistence requires a separate approved workflow.
public sealed class RacOrganizationHiringReader(IDbContextFactory<RacDbContext> factory)
{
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