using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RAC.Application;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Infrastructure;

// Consistent read-only capacity evidence, not hiring approval or proof of
// availability. Thresholds are declared planning inputs; reserved units are
// internal compute reservations, never actual spend or financial allocation.
public sealed class RacOrganizationLeadershipDemandReader(IDbContextFactory<RacDbContext> factory)
{
    private const int MaxSnapshotRows=10000;
    public sealed record LeaderLoad(string LeaderId,string Role,string State,int AssignedMembers,
        int RegisteredMembers,int ActiveMembers,int PendingHomologationMembers,long OutstandingTasks,
        decimal ReservedComputeUnits,bool DirectReportLimitExceeded,bool TaskLimitExceeded);
    public sealed record Snapshot(string EvidenceSha256,int MaxDirectReports,int MaxOutstandingTasks,
        IReadOnlyList<LeaderLoad> Leaders)
    {
        public bool RegistrationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public async Task<Snapshot> ReadAsync(int maxDirectReports,int maxOutstandingTasks,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var (snapshot,_)=await ReadWithinTransactionAsync(db,maxDirectReports,maxOutstandingTasks,ct);
        await tx.CommitAsync(ct);
        return snapshot;
    }

    internal static async Task<(Snapshot Snapshot,string EvidenceJson)> ReadWithinTransactionAsync(
        RacDbContext db,int maxDirectReports,int maxOutstandingTasks,CancellationToken ct,int? boundedSourceRows=null)
    {
        if(maxDirectReports<=0 || maxDirectReports>MaxSnapshotRows)throw new ArgumentOutOfRangeException(nameof(maxDirectReports));
        if(maxOutstandingTasks<=0)throw new ArgumentOutOfRangeException(nameof(maxOutstandingTasks));
        if(db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel!=System.Data.IsolationLevel.Serializable)
            throw new InvalidOperationException("A consistent leadership evidence transaction is required.");
        if(boundedSourceRows is <1 or >MaxSnapshotRows)throw new ArgumentOutOfRangeException(nameof(boundedSourceRows));
        var cap=boundedSourceRows??MaxSnapshotRows;
        var queue=db.AgentTasks.AsNoTracking().Where(x=>x.Status=="Pending"||x.Status=="Running");
        int? expectedRows=boundedSourceRows.HasValue?await queue.Take(cap+1).CountAsync(ct):null;
        if(expectedRows>cap)throw new InvalidOperationException("Leadership outstanding rows exceed capacity.");
        // Exact SQL grouping preserves raw case and length, then merges statuses
        // only after validation. The final V1 JSON has the original route shape.
        var grouped=await queue.GroupBy(x=>new{
                Leader=EF.Functions.Collate(x.Leader,"Latin1_General_100_BIN2"),
                Specialist=EF.Functions.Collate(x.Specialist,"Latin1_General_100_BIN2"),
                Status=EF.Functions.Collate(x.Status,"Latin1_General_100_BIN2"),
                LeaderBytes=EF.Functions.DataLength(x.Leader),SpecialistBytes=EF.Functions.DataLength(x.Specialist),
                StatusBytes=EF.Functions.DataLength(x.Status)})
            .Select(g=>new{g.Key.Leader,g.Key.Specialist,g.Key.Status,g.Key.LeaderBytes,g.Key.SpecialistBytes,g.Key.StatusBytes,Count=g.LongCount()})
            .Take(cap+1).ToArrayAsync(ct);
        if(grouped.Length>cap||grouped.Any(x=>x.Status is not ("Pending" or "Running")||
            x.LeaderBytes!=x.Leader.Length*2||x.SpecialistBytes!=x.Specialist.Length*2||x.StatusBytes!=x.Status.Length*2)||
            (expectedRows.HasValue&&grouped.Sum(x=>x.Count)!=expectedRows.Value))
            throw new InvalidOperationException("Leadership outstanding route aggregate inconsistent.");
        var outstanding=grouped.GroupBy(x=>(x.Leader,x.Specialist))
            .Select(g=>new{g.Key.Leader,g.Key.Specialist,Count=g.Sum(x=>x.Count)}).ToArray();
        // Names are required by the existing hierarchy validator, but never
        // included in the persisted evidence or response.
        var registry=await db.OrganizationMembers.AsNoTracking().OrderBy(x=>x.Id).Take(cap+1)
            .Select(x=>new{x.Id,x.Name,x.Role,x.ReportsTo,x.State,x.Essential}).ToArrayAsync(ct);
        var reservations=await db.OrganizationComputeReservations.AsNoTracking().OrderBy(x=>x.MemberId).Take(cap+1)
            .Select(x=>new{x.MemberId,x.Units}).ToArrayAsync(ct);
        if(registry.Length>cap||outstanding.Length>cap||reservations.Length>cap)
            throw new InvalidOperationException("Leadership evidence capacity exceeded.");
        RacOrganizationHierarchy.Validate(registry.Select(x=>new RacOrganization.Agent(x.Id,x.Name,x.Role,x.ReportsTo)));
        var byId=registry.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var directReports=registry.Where(x=>x.ReportsTo is not null).ToLookup(x=>x.ReportsTo!,StringComparer.Ordinal);
        var leaders=RacOrganization.Leaders.Select(x=>x.Id).Concat(directReports.Select(x=>x.Key)).Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        var workloadStates=new[]{"REGISTERED","ACTIVE","DRAINING"};
        foreach(var route in outstanding)
        {
            if(!byId.TryGetValue(route.Leader,out var leader)||!byId.TryGetValue(route.Specialist,out var member)||
                member.ReportsTo!=leader.Id||!workloadStates.Contains(leader.State)||!workloadStates.Contains(member.State))
                throw new InvalidOperationException("Invalid outstanding task routing or unavailable member.");
        }
        if(reservations.Any(x=>!byId.ContainsKey(x.MemberId)||x.Units<=0))
            throw new InvalidOperationException("Invalid compute reservation.");
        var reservedByMember=reservations.ToDictionary(x=>x.MemberId,x=>(decimal)x.Units,StringComparer.Ordinal);
        var taskCounts=outstanding.GroupBy(x=>x.Leader,StringComparer.Ordinal).ToDictionary(x=>x.Key,x=>x.Sum(y=>y.Count),StringComparer.Ordinal);
        var loads=leaders.Select(id=>{
            var leader=byId[id];
            var children=directReports[id].ToArray();
            var tasks=taskCounts.GetValueOrDefault(id);
            return new LeaderLoad(id,leader.Role,leader.State,children.Length,children.Count(x=>x.State=="REGISTERED"),
                children.Count(x=>x.State=="ACTIVE"),children.Count(x=>x.State=="PENDING_HOMOLOGATION"),tasks,
                children.Sum(x=>reservedByMember.GetValueOrDefault(x.Id)),children.Length>maxDirectReports,tasks>maxOutstandingTasks);
        }).ToArray();
        var source=JsonSerializer.SerializeToUtf8Bytes(new {
            Schema="RAC_LEADERSHIP_DEMAND_V1",maxDirectReports,maxOutstandingTasks,
            Members=registry.OrderBy(x=>x.Id,StringComparer.Ordinal).Select(x=>new {x.Id,x.Role,x.ReportsTo,x.State,x.Essential}),
            Outstanding=outstanding.OrderBy(x=>x.Leader,StringComparer.Ordinal).ThenBy(x=>x.Specialist,StringComparer.Ordinal),
            Reservations=reservations.OrderBy(x=>x.MemberId,StringComparer.Ordinal).Select(x=>new {x.MemberId,x.Units}),Loads=loads});
        return (new Snapshot(Convert.ToHexString(SHA256.HashData(source)),maxDirectReports,maxOutstandingTasks,Array.AsReadOnly(loads)),System.Text.Encoding.UTF8.GetString(source));
    }
}
