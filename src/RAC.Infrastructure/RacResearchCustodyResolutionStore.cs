using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Transition=RAC.Infrastructure.RacResearchCustodyIncidentInventory.Transition;
using Inventory=RAC.Infrastructure.RacResearchCustodyIncidentInventory.Inventory;

namespace RAC.Infrastructure;

// Human decision only; durable append-only typed audit rows, not organizational agent messages.
public sealed class RacResearchCustodyResolutionStore(IDbContextFactory<RacDbContext> factory,RacResearchCustodyIncidentInventory inventory)
{
    private const string Kind="CustodyResolution";
    public sealed record Resolution(Guid CorrelationId,Guid RecoveryId,string EvidenceDigest,Guid ReviewerId,string Justification,DateTimeOffset RecordedUtc)
    {
        public bool TradingAuthorized=>false;
        public bool IndependentValidation=>false;
    }
    public async Task<Resolution> ResolveAsync(Guid correlationId,string digest,string justification,Guid reviewerId,DateTimeOffset now,CancellationToken ct)
    {
        if(correlationId==Guid.Empty || reviewerId==Guid.Empty || digest is not {Length:64} ||
            !digest.All(Uri.IsHexDigit) || !ValidJustification(justification) || now.Offset!=TimeSpan.Zero)
            throw new ArgumentException("Invalid resolution request.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==reviewerId,ct);
        var humanId=reviewerId.ToString("D");
        if(user is null || !user.Enabled || user.Role is not (RacRoles.Administrator or RacRoles.RiskReviewer) ||
            await db.OrganizationMembers.AnyAsync(x=>x.Id==humanId,ct))throw new UnauthorizedAccessException();
        var snapshot=await inventory.ReadWithinAsync(db,now,ct);
        if(snapshot.Integrity!="MATCHED")throw new InvalidOperationException("Custody integrity incomplete.");
        var existing=snapshot.ResolvedIncidents.SingleOrDefault(x=>x.CorrelationId==correlationId);
        if(existing is not null)
        {
            if(existing.ReviewerId==reviewerId && existing.EvidenceDigest==digest && existing.Justification==justification)return existing;
            throw new InvalidOperationException("Resolution already recorded.");
        }
        var incident=snapshot.OpenIncidents.SingleOrDefault(x=>x.CorrelationId==correlationId);
        if(incident?.ResolutionDigest is null || incident.ResolutionDigest!=digest || snapshot.RecoveryId is not Guid recovery)
            throw new InvalidOperationException("Current recovery evidence required.");
        var decision=new Resolution(correlationId,recovery,digest,reviewerId,justification,now);
        db.AgentMessages.Add(new RacAgentMessageRecord{Id=Id(decision),CorrelationId=correlationId,
            Sender="research-custody-human",Recipient="research-custody-audit",Kind=Kind,Content=JsonSerializer.Serialize(decision),CreatedUtc=now});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return decision;
    }

    internal static async Task<Inventory> ApplyAsync(RacDbContext db,Guid streamId,Inventory snapshot,List<Transition> transitions,DateTimeOffset now,CancellationToken ct)
    {
        if(snapshot.Integrity!="MATCHED")return snapshot;
        var ids=transitions.Select(x=>x.Incident.CorrelationId).ToArray();
        var rows=await db.AgentMessages.AsNoTracking().Where(x=>x.Kind==Kind && ids.Contains(x.CorrelationId))
            .Take(RacResearchCustodyIncidentInventory.MaxRows+1).ToArrayAsync(ct);
        if(rows.Length>RacResearchCustodyIncidentInventory.MaxRows)throw new InvalidDataException("Resolution capacity exceeded.");
        var resolved=new List<Resolution>();
        var invalid=snapshot with {Integrity="INCOMPLETE"};
        foreach(var group in rows.GroupBy(x=>x.CorrelationId))
        {
            if(group.Count()!=1)return invalid;
            var row=group.Single();
            try
            {
                var decision=JsonSerializer.Deserialize<Resolution>(row.Content);
                if(decision is null)return invalid;
                var source=transitions.Single(x=>x.Incident.CorrelationId==group.Key);
                var recovery=transitions.SingleOrDefault(x=>x.Incident.CorrelationId==decision.RecoveryId);
                if(row.Content!=JsonSerializer.Serialize(decision) || row.Id!=Id(decision) ||
                    row.Sender!="research-custody-human" || row.Recipient!="research-custody-audit" ||
                    decision.CorrelationId!=group.Key || decision.ReviewerId==Guid.Empty || !ValidJustification(decision.Justification) ||
                    row.CreatedUtc!=decision.RecordedUtc || row.CreatedUtc>now || row.CreatedUtc<source.ReadyUtc ||
                    recovery is null || row.CreatedUtc<recovery.ReadyUtc || !Eligible(source,recovery) ||
                    decision.EvidenceDigest!=Digest(streamId,source,recovery))return invalid;
                resolved.Add(decision);
            }
            catch(Exception ex) when(ex is JsonException or InvalidOperationException){return invalid;}
        }
        var latest=transitions.OrderByDescending(x=>x.Incident.Sequence).First();
        var open=snapshot.OpenIncidents.Where(x=>!resolved.Any(r=>r.CorrelationId==x.CorrelationId)).Select(x=>{
            var source=transitions.Single(t=>t.Incident.CorrelationId==x.CorrelationId);
            return Eligible(source,latest)?x with {ResolutionDigest=Digest(streamId,source,latest)}:x;
        }).ToArray();
        return snapshot with {OpenIncidents=open,ResolvedIncidents=resolved.OrderByDescending(x=>x.RecordedUtc).ToArray(),RecoveryId=latest.Incident.CorrelationId};
    }

    private static bool Eligible(Transition source,Transition recovery)=>source.Complete && recovery.Complete &&
        source.Incident.ObservedState!="CONSISTENT" && recovery.Incident.ObservedState=="CONSISTENT" &&
        source.Incident.Sequence<recovery.Incident.Sequence && source.Incident.ObservedUtc<recovery.Incident.ObservedUtc;
    private static string Digest(Guid streamId,Transition source,Transition recovery)=>Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{Schema="RAC_CUSTODY_RESOLUTION_V1",StreamId=streamId,Source=source,Recovery=recovery}))));
    private static Guid Id(Resolution resolution)=>new(SHA256.HashData(Encoding.UTF8.GetBytes("RAC-CUSTODY-RESOLUTION-V1:"+JsonSerializer.Serialize(resolution))).AsSpan(0,16));
    private static bool ValidJustification(string? value)=>value is {Length:>=12 and <=1000} && value==value.Trim() && !value.Any(char.IsControl);
}