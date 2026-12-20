using Microsoft.EntityFrameworkCore;
using RAC.Domain;
namespace RAC.Infrastructure;

// Internal service. Caller must authenticate the owner.
public sealed class RacOrganizationEvaluationPolicyStore(IDbContextFactory<RacDbContext> factory)
{
    public async Task<RacOrganizationEvaluationPolicy?> ReadAsync(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        return await db.OrganizationEvaluationPolicies.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==1,ct);
    }
    public async Task<bool> SetAsync(int seconds,int gaps,DateTimeOffset? expected,Guid ownerId,CancellationToken ct)
    {
        if(seconds<60 || seconds>2592000 || gaps<2 || gaps>1000 || ownerId==Guid.Empty)
            throw new ArgumentException("Invalid evaluation policy.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Provisioning lock unavailable', 1;",ct);
        var policy=await db.OrganizationEvaluationPolicies.SingleOrDefaultAsync(x=>x.Id==1,ct);
        if(policy?.RecordedUtc!=expected) throw new InvalidOperationException("Evaluation policy changed.");
        if(policy?.IntervalSeconds==seconds && policy.RequiredGaps==gaps) return false;
        var previousSeconds=policy?.IntervalSeconds;
        var previousGaps=policy?.RequiredGaps;
        if(policy is null)
        {
            policy=new RacOrganizationEvaluationPolicy{Id=1};
            db.OrganizationEvaluationPolicies.Add(policy);
        }
        policy.IntervalSeconds=seconds;
        policy.RequiredGaps=gaps;
        policy.OwnerId=ownerId;
        var now=DateTimeOffset.UtcNow;
        policy.RecordedUtc=expected.HasValue && now<=expected.Value?expected.Value.AddTicks(1):now;
        db.OrganizationEvaluationPolicyChanges.Add(new RacOrganizationEvaluationPolicyChange{
            Id=Guid.NewGuid(),OwnerId=ownerId,PreviousSeconds=previousSeconds,PreviousGaps=previousGaps,
            IntervalSeconds=seconds,RequiredGaps=gaps,RecordedUtc=policy.RecordedUtc
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
