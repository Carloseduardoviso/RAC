using Microsoft.EntityFrameworkCore;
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
        var tasks=await db.AgentTasks.AsNoTracking()
            .Where(x=>x.Status=="Pending" || x.Status=="Running")
            .GroupBy(x=>new {x.Specialist,x.Leader})
            .Select(g=>new {g.Key.Specialist,g.Key.Leader,Count=g.Count()})
            .ToListAsync(ct);
        var members=await db.OrganizationMembers.AsNoTracking()
            .Select(x=>new RacOrganizationDemand.Member(x.Id,x.Role,x.State,x.Asset))
            .ToListAsync(ct);
        var reports=new List<RacOrganizationDemand.Workload>();
        foreach(var task in tasks)
        {
            var specialist=RacOrganization.Specialists.SingleOrDefault(x=>x.Id==task.Specialist && x.ReportsTo==task.Leader)
                ?? throw new InvalidOperationException("Unknown task routing.");
            reports.Add(new(specialist.Role,null,task.Count,capacityPerSpecialist,"tasks:"+specialist.Id));
        }
        var gaps=RacOrganizationDemand.Detect(reports,members);
        await tx.CommitAsync(ct);
        return gaps;
    }
}