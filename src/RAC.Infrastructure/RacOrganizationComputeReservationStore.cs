using Microsoft.EntityFrameworkCore;
using RAC.Domain;
namespace RAC.Infrastructure;

// Internal compute-only reservation. The ceiling is caller supplied, not authenticated.
public sealed class RacOrganizationComputeReservationStore(IDbContextFactory<RacDbContext> factory)
{
    // Read-only persisted reservation total; excludes unmetered compute usage.
    public async Task<decimal> ReadReservedUnitsAsync(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        var amounts=await db.OrganizationComputeReservations.AsNoTracking().Select(x=>x.Units).ToListAsync(ct);
        return amounts.Sum(x=>(decimal)x);
    }

    public async Task<bool> ReserveAsync(string memberId,long units,long ceiling,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(memberId)||units<=0||ceiling<0)
            throw new ArgumentException("Invalid compute reservation.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Provisioning lock unavailable', 1;",ct);
        var member=await db.OrganizationMembers.SingleOrDefaultAsync(x=>x.Id==memberId,ct);
        if(member is null || member.Id!=memberId || member.State!="PENDING_HOMOLOGATION")
            throw new InvalidOperationException("Member unavailable for reservation.");
        var existing=await db.OrganizationComputeReservations.SingleOrDefaultAsync(x=>x.MemberId==memberId,ct);
        if(existing!=null)
        {
            if(existing.Units!=units) throw new InvalidOperationException("Conflicting compute reservation.");
            return false;
        }
        var amounts=await db.OrganizationComputeReservations.Select(x=>x.Units).ToListAsync(ct);
        var remaining=ceiling;
        foreach(var amount in amounts)
        {
            if(amount>remaining) throw new InvalidOperationException("Compute ceiling exhausted.");
            remaining-=amount;
        }
        if(units>remaining) throw new InvalidOperationException("Compute ceiling exhausted.");
        db.OrganizationComputeReservations.Add(new RacOrganizationComputeReservation{MemberId=memberId,Units=units,RecordedUtc=DateTimeOffset.UtcNow});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
