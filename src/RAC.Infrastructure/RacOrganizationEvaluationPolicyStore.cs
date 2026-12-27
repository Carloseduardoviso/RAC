using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using RAC.Domain;
namespace RAC.Infrastructure;

// HTTP owner writes revalidate the exact persisted session; internal callers retain their existing contract.
public sealed class RacOrganizationEvaluationPolicyStore(IDbContextFactory<RacDbContext> factory)
{
    public async Task<RacOrganizationEvaluationPolicy?> ReadAsync(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        return await db.OrganizationEvaluationPolicies.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==1,ct);
    }
    public sealed record ChangeReceipt(bool Changed,int IntervalSeconds,int RequiredGaps,DateTimeOffset RecordedUtc);

    public async Task<bool> SetAsync(int seconds,int gaps,DateTimeOffset? expected,Guid ownerId,CancellationToken ct)
        =>(await SetCoreAsync(seconds,gaps,expected,ownerId,null,ct)).Changed;

    public Task<ChangeReceipt> SetForOwnerAsync(int seconds,int gaps,DateTimeOffset? expected,ClaimsPrincipal principal,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var owner=RacBrainDepartmentGraphReader.RequirePrincipal(principal);
        return SetCoreAsync(seconds,gaps,expected,owner.OwnerId,owner.SessionId,ct);
    }

    private async Task<ChangeReceipt> SetCoreAsync(int seconds,int gaps,DateTimeOffset? expected,Guid ownerId,Guid? sessionId,CancellationToken ct)
    {
        if(seconds<60 || seconds>2592000 || gaps<2 || gaps>1000 || ownerId==Guid.Empty)
            throw new ArgumentException("Invalid evaluation policy.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Provisioning lock unavailable', 1;",ct);
        if(sessionId.HasValue)await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,ownerId,sessionId.Value,DateTimeOffset.UtcNow,ct);
        var policy=await db.OrganizationEvaluationPolicies.SingleOrDefaultAsync(x=>x.Id==1,ct);
        if(policy?.RecordedUtc!=expected) throw new InvalidOperationException("Evaluation policy changed.");
        if(policy?.IntervalSeconds==seconds && policy.RequiredGaps==gaps)
        {
            var unchanged=new ChangeReceipt(false,policy.IntervalSeconds,policy.RequiredGaps,policy.RecordedUtc);
            if(sessionId.HasValue)
            {
                await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,ownerId,sessionId.Value,DateTimeOffset.UtcNow,ct);
                ct.ThrowIfCancellationRequested();
                await tx.CommitAsync(ct);
            }
            return unchanged;
        }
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
        // Bind the receipt to this transaction, never re-read a policy that
        // another authorized change could replace immediately after commit.
        var receipt=new ChangeReceipt(true,policy.IntervalSeconds,policy.RequiredGaps,policy.RecordedUtc);
        if(sessionId.HasValue)await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,ownerId,sessionId.Value,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return receipt;
    }
}
