using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
namespace RAC.Infrastructure;

public sealed class RacOrganizationProvisioningStore(IDbContextFactory<RacDbContext> factory)
{
    public async Task<bool> RegisterAsync(string id,string name,string role,CancellationToken ct,string? asset=null)
    {
        var p=RacOrganizationFactory.Create(id,name,role,asset);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Provisioning lock unavailable', 1;",ct);
        var existing=await db.OrganizationMembers.SingleOrDefaultAsync(x=>x.Id==p.Id,ct);
        if(existing!=null)
        {
            if(existing.Name!=p.Name||existing.Role!=p.Role||existing.ReportsTo!=p.ReportsTo||existing.Asset!=p.Asset)
                throw new InvalidOperationException("Conflicting organization identity.");
            return false;
        }
        if(!await db.OrganizationMembers.AnyAsync(x=>x.Id==p.ReportsTo&&x.State=="REGISTERED",ct))
            throw new InvalidOperationException("Supervisor unavailable.");
        var hierarchy=await db.OrganizationMembers.AsNoTracking()
            .Select(x=>new RacOrganization.Agent(x.Id,x.Name,x.Role,x.ReportsTo)).ToListAsync(ct);
        hierarchy.Add(new RacOrganization.Agent(p.Id,p.Name,p.Role,p.ReportsTo));
        RacOrganizationHierarchy.Validate(hierarchy);
        var now=DateTimeOffset.UtcNow;
        db.OrganizationMembers.Add(new RacOrganizationMember{Id=p.Id,Name=p.Name,Role=p.Role,
            Asset=p.Asset,ReportsTo=p.ReportsTo,State=p.State,Essential=false,CreatedUtc=now});
        db.OrganizationLifecycle.Add(new RacOrganizationLifecycle{MemberId=p.Id,State=p.State,
            Reason="VIRTUAL_PROVISIONING_PROPOSAL",RecordedUtc=now});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
