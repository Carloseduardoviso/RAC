using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
namespace RAC.Infrastructure;

public sealed class RacOrganizationProvisioningStore(IDbContextFactory<RacDbContext> factory)
{
    public Task<bool> RegisterAsync(string id,string name,string role,CancellationToken ct,string? asset=null)
        => RegisterCoreAsync(id,name,role,ct,asset,null,null,null);

    // Explicit caller-provided ceiling, not an authenticated budget approval.
    public Task<bool> RegisterWithinCapacityAsync(string id,string name,string role,int maxMembers,CancellationToken ct,string? asset=null)
    {
        if(maxMembers<0) throw new ArgumentOutOfRangeException(nameof(maxMembers));
        return RegisterCoreAsync(id,name,role,ct,asset,maxMembers,null,null);
    }

    // Internal opt-in path; ceilings are declared, not authenticated approvals.
    public Task<bool> RegisterWithReservationAsync(string id,string name,string role,int maxMembers,long units,long ceiling,CancellationToken ct,string? asset=null)
    {
        if(maxMembers<0 || units<=0 || ceiling<0) throw new ArgumentException("Invalid capacity limits.");
        return RegisterCoreAsync(id,name,role,ct,asset,maxMembers,units,ceiling);
    }

    // Persistent ceiling path. Missing configuration denies new reservations.
    public Task<bool> RegisterWithinPersistedBudgetAsync(string id,string name,string role,int maxMembers,long units,CancellationToken ct,string? asset=null)
    {
        if(maxMembers<0 || units<=0) throw new ArgumentException("Invalid capacity limits.");
        return RegisterCoreAsync(id,name,role,ct,asset,maxMembers,units,null);
    }

    // Opt-in guarded path for isolated testing. The caller must still provide separately
    // authenticated owner approval and independent human reviews before any operational use.
    // Legacy registration APIs remain unchanged for compatibility.
    public async Task<bool> RegisterWithinPersistedPolicyAsync(
        string id,string name,string role,int maxMembers,long units,
        int capacityPerSpecialist,CancellationToken ct,string? asset=null)
    {
        if(maxMembers<0 || units<=0 || capacityPerSpecialist<=0)
            throw new ArgumentException("Invalid guarded registration limits.");
        var proposal=RacOrganizationFactory.Create(id,name,role,asset);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Provisioning lock unavailable', 1;",ct);

        var existing=await db.OrganizationMembers.SingleOrDefaultAsync(x=>x.Id==proposal.Id,ct);
        if(existing is not null)
        {
            if(existing.Name!=proposal.Name || existing.Role!=proposal.Role ||
               existing.ReportsTo!=proposal.ReportsTo || existing.Asset!=proposal.Asset)
                throw new InvalidOperationException("Conflicting organization identity.");
            var oldReservation=await db.OrganizationComputeReservations
                .SingleOrDefaultAsync(x=>x.MemberId==proposal.Id,ct);
            if(oldReservation?.Units!=units)
                throw new InvalidOperationException("Conflicting compute reservation.");
            return false;
        }

        var budget=await db.OrganizationComputeBudgets.AsNoTracking()
            .Where(x=>x.Id==1).Select(x=>(long?)x.ApprovedUnits).SingleOrDefaultAsync(ct);
        if(budget is null) throw new InvalidOperationException("Compute budget not configured.");
        var policy=await db.OrganizationEvaluationPolicies.AsNoTracking()
            .SingleOrDefaultAsync(x=>x.Id==1,ct);
        if(policy is null) throw new InvalidOperationException("Evaluation policy not configured.");
        if(await db.OrganizationMembers.CountAsync(ct)>=maxMembers)
            throw new InvalidOperationException("Organization capacity exhausted.");
        if(!await db.OrganizationMembers.AnyAsync(x=>x.Id==proposal.ReportsTo && x.State=="REGISTERED",ct))
            throw new InvalidOperationException("Supervisor unavailable.");

        var now=DateTimeOffset.UtcNow;
        var lastProvisioning=await db.OrganizationLifecycle.AsNoTracking()
            .Where(x=>x.Reason=="VIRTUAL_PROVISIONING_PROPOSAL")
            .MaxAsync(x=>(DateTimeOffset?)x.RecordedUtc,ct);
        var interval=TimeSpan.FromSeconds(policy.IntervalSeconds);
        if(lastProvisioning.HasValue && now-lastProvisioning.Value<interval)
            throw new InvalidOperationException("Evaluation cooldown active.");
        var observations=await db.OrganizationDemandEvaluations.AsNoTracking()
            .OrderByDescending(x=>x.RecordedUtc).Take(policy.RequiredGaps).ToListAsync(ct);
        if(observations.Count!=policy.RequiredGaps)
            throw new InvalidOperationException("Sustained demand not verified.");
        DateTimeOffset? previous=null;
        foreach(var observation in observations)
        {
            if(!observation.HasGap || observation.RecordedUtc>now ||
                (lastProvisioning.HasValue && observation.RecordedUtc<=lastProvisioning.Value))
                throw new InvalidOperationException("Sustained demand not verified.");
            var elapsed=(previous??now)-observation.RecordedUtc;
            if(elapsed>interval+interval || (previous.HasValue && elapsed<interval))
                throw new InvalidOperationException("Sustained demand not verified.");
            previous=observation.RecordedUtc;
        }
        var gaps=await RacOrganizationDemandReader.ReadWithinTransactionAsync(db,capacityPerSpecialist,ct);
        if(!gaps.Any(x=>x.Role==proposal.Role && x.MissingAgents>0 &&
            string.Equals(x.Asset,proposal.Asset,StringComparison.Ordinal)))
            throw new InvalidOperationException("Current capacity gap not verified.");
        var remaining=budget.Value;
        var amounts=await db.OrganizationComputeReservations.AsNoTracking()
            .Select(x=>x.Units).ToListAsync(ct);
        foreach(var amount in amounts)
        {
            if(amount>remaining) throw new InvalidOperationException("Compute ceiling exhausted.");
            remaining-=amount;
        }
        if(units>remaining) throw new InvalidOperationException("Compute ceiling exhausted.");
        var hierarchy=await db.OrganizationMembers.AsNoTracking()
            .Select(x=>new RacOrganization.Agent(x.Id,x.Name,x.Role,x.ReportsTo)).ToListAsync(ct);
        hierarchy.Add(new RacOrganization.Agent(proposal.Id,proposal.Name,proposal.Role,proposal.ReportsTo));
        RacOrganizationHierarchy.Validate(hierarchy);
        db.OrganizationComputeReservations.Add(new RacOrganizationComputeReservation{
            MemberId=proposal.Id,Units=units,RecordedUtc=now});
        db.OrganizationMembers.Add(new RacOrganizationMember{
            Id=proposal.Id,Name=proposal.Name,Role=proposal.Role,Asset=proposal.Asset,
            ReportsTo=proposal.ReportsTo,State=proposal.State,Essential=false,CreatedUtc=now});
        db.OrganizationLifecycle.Add(new RacOrganizationLifecycle{
            MemberId=proposal.Id,State=proposal.State,Reason="VIRTUAL_PROVISIONING_PROPOSAL",RecordedUtc=now});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
    private async Task<bool> RegisterCoreAsync(string id,string name,string role,CancellationToken ct,string? asset,int? maxMembers,long? units,long? ceiling)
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
            if(units.HasValue)
            {
                var reservation=await db.OrganizationComputeReservations.SingleOrDefaultAsync(x=>x.MemberId==p.Id,ct);
                if(reservation is null || reservation.Units!=units.Value)
                    throw new InvalidOperationException("Conflicting compute reservation.");
            }
            return false;
        }
        if(maxMembers.HasValue && await db.OrganizationMembers.CountAsync(ct)>=maxMembers.Value)
            throw new InvalidOperationException("Organization capacity exhausted.");
        if(!await db.OrganizationMembers.AnyAsync(x=>x.Id==p.ReportsTo&&x.State=="REGISTERED",ct))
            throw new InvalidOperationException("Supervisor unavailable.");
        var hierarchy=await db.OrganizationMembers.AsNoTracking()
            .Select(x=>new RacOrganization.Agent(x.Id,x.Name,x.Role,x.ReportsTo)).ToListAsync(ct);
        hierarchy.Add(new RacOrganization.Agent(p.Id,p.Name,p.Role,p.ReportsTo));
        RacOrganizationHierarchy.Validate(hierarchy);
        if(units.HasValue)
        {
            var remaining=ceiling ?? (await db.OrganizationComputeBudgets.AsNoTracking()
                .Where(x=>x.Id==1).Select(x=>(long?)x.ApprovedUnits).SingleOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("Compute budget not configured."));
            var amounts=await db.OrganizationComputeReservations.Select(x=>x.Units).ToListAsync(ct);
            foreach(var amount in amounts)
            {
                if(amount>remaining) throw new InvalidOperationException("Compute ceiling exhausted.");
                remaining-=amount;
            }
            if(units.Value>remaining) throw new InvalidOperationException("Compute ceiling exhausted.");
        }
        var now=DateTimeOffset.UtcNow;
        if(units.HasValue)
            db.OrganizationComputeReservations.Add(new RacOrganizationComputeReservation{MemberId=p.Id,Units=units.Value,RecordedUtc=now});
        db.OrganizationMembers.Add(new RacOrganizationMember{Id=p.Id,Name=p.Name,Role=p.Role,
            Asset=p.Asset,ReportsTo=p.ReportsTo,State=p.State,Essential=false,CreatedUtc=now});
        db.OrganizationLifecycle.Add(new RacOrganizationLifecycle{MemberId=p.Id,State=p.State,
            Reason="VIRTUAL_PROVISIONING_PROPOSAL",RecordedUtc=now});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
