using Microsoft.EntityFrameworkCore;
using RAC.Domain;
namespace RAC.Infrastructure;

public sealed class RacOrganizationDemandEvaluationStore(IDbContextFactory<RacDbContext> factory,TimeProvider? clock=null)
{
    public async Task<bool> RecordAsync(Guid id,int capacityPerSpecialist,TimeSpan minimumInterval,CancellationToken ct)
    {
        if(id==Guid.Empty || capacityPerSpecialist<=0 || minimumInterval<=TimeSpan.Zero)
            throw new ArgumentException("Invalid evaluation parameters.");
        if(minimumInterval<TimeSpan.FromMinutes(1)) minimumInterval=TimeSpan.FromMinutes(1);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Provisioning lock unavailable', 1;",ct);
        if(await db.OrganizationDemandEvaluations.AnyAsync(x=>x.Id==id,ct)) return false;
        var now=(clock??TimeProvider.System).GetUtcNow();
        var policy=await db.OrganizationEvaluationPolicies.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==1,ct);
        if(policy is not null&&minimumInterval<TimeSpan.FromSeconds(policy.IntervalSeconds))
            minimumInterval=TimeSpan.FromSeconds(policy.IntervalSeconds);
        var last=await db.OrganizationDemandEvaluations.MaxAsync(x=>(DateTimeOffset?)x.RecordedUtc,ct);
        if(last.HasValue && now-last.Value<minimumInterval) return false;
        var gaps=await RacOrganizationDemandReader.ReadWithinTransactionAsync(db,capacityPerSpecialist,ct);
        var header=new RacOrganizationDemandEvaluation{Id=id,RecordedUtc=now,HasGap=gaps.Any()};
        db.OrganizationDemandEvaluations.Add(header);
        // Keep unconfigured observations diagnostic-only; never backfill the
        // legacy header or treat it as scoped evidence.
        if(policy is not null)
            db.OrganizationDemandEvaluationEvidence.Add(RacOrganizationSustainedDemand.Create(header,policy,capacityPerSpecialist,gaps));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
