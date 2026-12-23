using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using RAC.Application;

namespace RAC.Infrastructure;

// Read-only planning snapshot. No task mutation or agent activation.
public sealed class RacOrganizationDemandReader(IDbContextFactory<RacDbContext> factory)
{
    public async Task<IReadOnlyList<RacOrganizationDemand.Gap>> ReadAsync(
        int capacityPerSpecialist, CancellationToken ct)
    {
        if(capacityPerSpecialist<=0)
            throw new ArgumentOutOfRangeException(nameof(capacityPerSpecialist));
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var gaps=await ReadWithinTransactionAsync(db,capacityPerSpecialist,ct);
        await tx.CommitAsync(ct);
        return gaps;
    }

    private const int MaximumOutstandingTasks=10000;
    private const int MaximumRegistryMembers=10000;

    // Read-only University consumer: authenticated owner and demand from a
    // single serializable snapshot. Capacity is a caller assumption only.
    public async Task<IReadOnlyList<RacOrganizationDemand.Gap>> ReadForOwnerAsync(
        ClaimsPrincipal principal,int capacityPerSpecialist,CancellationToken ct)
    {
        if(capacityPerSpecialist is <1 or >1000)
            throw new ArgumentOutOfRangeException(nameof(capacityPerSpecialist));
        var owner=RacBrainDepartmentGraphReader.RequirePrincipal(principal);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,DateTimeOffset.UtcNow,ct);
        var applied=await db.Database.GetAppliedMigrationsAsync(ct);
        if(!applied.Contains("20261202004816_OrganizationRegistry",StringComparer.Ordinal)||
            !applied.Contains("20261125121842_RacAgentTasks",StringComparer.Ordinal))
            throw new InvalidOperationException("Demand registry unavailable.");
        var gaps=await ReadWithinTransactionAsync(db,capacityPerSpecialist,ct);
        await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return gaps;
    }

    internal static async Task<IReadOnlyList<RacOrganizationDemand.Gap>> ReadWithinTransactionAsync(
        RacDbContext db,int capacityPerSpecialist,CancellationToken ct)
    {
        if(capacityPerSpecialist<=0)
            throw new ArgumentOutOfRangeException(nameof(capacityPerSpecialist));
        if(db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Demand revalidation requires a transaction.");
        // Scope only outstanding tasks. SQL aggregates, not task IDs/bodies.
        // Bound the number of source rows before grouping, then the materialized
        // cardinality. SQL collation and length preserve exact routing/case.
        var outstanding=db.AgentTasks.AsNoTracking().Where(x=>x.Status=="Pending" || x.Status=="Running");
        var count=await outstanding.Take(MaximumOutstandingTasks+1).CountAsync(ct);
        if(count>MaximumOutstandingTasks)throw new InvalidOperationException("Demand queue exceeds capacity.");
        var tasks=await outstanding.GroupBy(x=>new{
                Specialist=EF.Functions.Collate(x.Specialist,"Latin1_General_100_BIN2"),
                Leader=EF.Functions.Collate(x.Leader,"Latin1_General_100_BIN2"),
                Status=EF.Functions.Collate(x.Status,"Latin1_General_100_BIN2"),
                SpecialistBytes=EF.Functions.DataLength(x.Specialist),
                LeaderBytes=EF.Functions.DataLength(x.Leader),
                StatusBytes=EF.Functions.DataLength(x.Status)})
            .Select(g=>new{g.Key.Specialist,g.Key.Leader,g.Key.Status,g.Key.SpecialistBytes,
                g.Key.LeaderBytes,g.Key.StatusBytes,Count=g.Count()})
            .Take(MaximumOutstandingTasks+1).ToArrayAsync(ct);
        if(tasks.Length>MaximumOutstandingTasks||tasks.Sum(x=>(long)x.Count)!=count)
            throw new InvalidOperationException("Demand queue aggregate inconsistent.");
        var registry=await db.OrganizationMembers.AsNoTracking().OrderBy(x=>x.Id).Take(MaximumRegistryMembers+1)
            .Select(x=>new{x.Id,x.Role,x.State,x.Asset,x.ReportsTo}).ToArrayAsync(ct);
        if(registry.Length>MaximumRegistryMembers||
            registry.Select(x=>x.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=registry.Length)
            throw new InvalidOperationException("Demand registry capacity or identity conflict.");
        var byId=registry.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var members=registry.Select(x=>new RacOrganizationDemand.Member(x.Id,x.Role,x.State,x.Asset)).ToList();
        var reports=new List<RacOrganizationDemand.Workload>();
        foreach(var route in tasks.GroupBy(x=>(x.Specialist,x.Leader)))
        {
            ct.ThrowIfCancellationRequested();
            if(route.Any(x=>x.Status is not ("Pending" or "Running")||
                x.SpecialistBytes!=x.Specialist.Length*2||x.LeaderBytes!=x.Leader.Length*2||
                x.StatusBytes!=x.Status.Length*2)||!byId.TryGetValue(route.Key.Specialist,out var specialist)||
                specialist.ReportsTo!=route.Key.Leader||specialist.State!="REGISTERED"||
                !RacOrganization.Specialists.Any(y=>y.Role==specialist.Role))
                throw new InvalidOperationException("Unknown task routing.");
            reports.Add(new(specialist.Role,null,route.Sum(x=>x.Count),capacityPerSpecialist,"tasks:"+specialist.Id));
        }
        try{return RacOrganizationDemand.Detect(reports,members);}
        catch(ArgumentException ex){throw new InvalidOperationException("Demand registry inconsistent.",ex);}

    }
}