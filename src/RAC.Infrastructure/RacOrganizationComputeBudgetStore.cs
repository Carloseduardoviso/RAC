using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using RAC.Domain;
namespace RAC.Infrastructure;

// Compute only. HTTP owner writes revalidate the exact persisted session; internal callers retain their existing contract.
public sealed class RacOrganizationComputeBudgetStore(IDbContextFactory<RacDbContext> factory)
{
    public async Task<long?> ReadAsync(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        return await db.OrganizationComputeBudgets.AsNoTracking().Where(x=>x.Id==1)
            .Select(x=>(long?)x.ApprovedUnits).SingleOrDefaultAsync(ct);
    }

    public Task<bool> SetAsync(long units,long? expected,Guid ownerId,CancellationToken ct)
        =>SetCoreAsync(units,expected,ownerId,null,ct);

    public Task<bool> SetForOwnerAsync(long units,long? expected,ClaimsPrincipal principal,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var owner=RacBrainDepartmentGraphReader.RequirePrincipal(principal);
        return SetCoreAsync(units,expected,owner.OwnerId,owner.SessionId,ct);
    }

    private async Task<bool> SetCoreAsync(long units,long? expected,Guid ownerId,Guid? sessionId,CancellationToken ct)
    {
        if(units<0 || expected<0 || ownerId==Guid.Empty) throw new ArgumentException("Invalid compute budget.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Provisioning lock unavailable', 1;",ct);
        if(sessionId.HasValue)await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,ownerId,sessionId.Value,DateTimeOffset.UtcNow,ct);
        var budget=await db.OrganizationComputeBudgets.SingleOrDefaultAsync(x=>x.Id==1,ct);
        if(budget?.ApprovedUnits!=expected) throw new InvalidOperationException("Compute budget changed.");
        var amounts=await db.OrganizationComputeReservations.Select(x=>x.Units).ToListAsync(ct);
        if(amounts.Sum(x=>(decimal)x)>units) throw new InvalidOperationException("Budget below existing reservations.");
        if(budget?.ApprovedUnits==units)
        {
            if(sessionId.HasValue)
            {
                await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,ownerId,sessionId.Value,DateTimeOffset.UtcNow,ct);
                ct.ThrowIfCancellationRequested();
                await tx.CommitAsync(ct);
            }
            return false;
        }
        if(budget is null)
            db.OrganizationComputeBudgets.Add(new RacOrganizationComputeBudget{Id=1,ApprovedUnits=units,RecordedUtc=DateTimeOffset.UtcNow});
        else
        {
            budget.ApprovedUnits=units;
            budget.RecordedUtc=DateTimeOffset.UtcNow;
        }
        db.OrganizationComputeBudgetChanges.Add(new RacOrganizationComputeBudgetChange{
            Id=Guid.NewGuid(),OwnerId=ownerId,PreviousUnits=expected,ApprovedUnits=units,RecordedUtc=DateTimeOffset.UtcNow});
        await db.SaveChangesAsync(ct);
        if(sessionId.HasValue)await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,ownerId,sessionId.Value,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return true;
    }
}
