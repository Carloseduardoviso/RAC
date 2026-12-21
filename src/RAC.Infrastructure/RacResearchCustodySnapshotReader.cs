using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Infrastructure;

// Read-only capture: all custody-tagged inbox rows, with semantic reconciliation for the requested stream.
// No signing key, external call, worker, or operational registration.
public sealed class RacResearchCustodySnapshotReader(IDbContextFactory<RacDbContext> factory)
{
    public async Task<ResearchCustodySnapshotAttestation.Snapshot> CaptureAsync(Guid streamId,DateTimeOffset now,CancellationToken ct)
    {
        if(streamId==Guid.Empty || now.Offset!=TimeSpan.Zero)throw new ArgumentException("Invalid snapshot scope.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        return await CaptureWithinAsync(db,streamId,now,ct);
    }

    public async Task<ResearchCustodySnapshotAttestation.Snapshot> CaptureForHumanAsync(Guid streamId,Guid reviewerId,DateTimeOffset now,CancellationToken ct)
    {
        if(streamId==Guid.Empty || reviewerId==Guid.Empty || now.Offset!=TimeSpan.Zero)throw new ArgumentException("Invalid snapshot scope.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==reviewerId,ct);
        var humanId=reviewerId.ToString("D");
        if(user is null || !user.Enabled || user.Role is not (RacRoles.Administrator or RacRoles.RiskReviewer) ||
            await db.OrganizationMembers.AnyAsync(x=>x.Id==humanId,ct))throw new UnauthorizedAccessException();
        return await CaptureWithinAsync(db,streamId,now,ct);
    }

    private async Task<ResearchCustodySnapshotAttestation.Snapshot> CaptureWithinAsync(RacDbContext db,Guid streamId,DateTimeOffset now,CancellationToken ct)
    {
        const int limit=ResearchCustodySnapshotAttestation.MaxRowsPerKind;
        var rows=await db.AgentMessages.AsNoTracking().Where(x=>
            x.Kind=="CustodyNotice" || x.Kind=="CustodyReceipt" || x.Kind=="CustodyResolution" ||
            x.Sender=="research-custody-monitor" || x.Sender=="research-custody-reader" ||
            x.Sender=="research-custody-human" || x.Recipient=="research-custody-audit")
            .Take(limit*3+1).ToArrayAsync(ct);
        if(rows.Length>limit*3)throw new InvalidDataException("Custody snapshot capacity exceeded.");
        var notices=rows.Count(x=>x.Kind=="CustodyNotice");
        var receipts=rows.Count(x=>x.Kind=="CustodyReceipt");
        var resolutions=rows.Count(x=>x.Kind=="CustodyResolution");
        if(notices>limit || receipts>limit || resolutions>limit)throw new InvalidDataException("Custody snapshot capacity exceeded.");
        var noticeIds=rows.Where(x=>x.Kind=="CustodyNotice").Select(x=>x.CorrelationId).ToHashSet();
        bool malformed=rows.Any(x=>x.Id==Guid.Empty || x.CorrelationId==Guid.Empty || x.CreatedUtc.Offset!=TimeSpan.Zero ||
            x.CreatedUtc>now || x.Content.Length>4096 || !ValidRoute(x) ||
            (x.Kind!="CustodyNotice" && !noticeIds.Contains(x.CorrelationId)));
        var inventory=await new RacResearchCustodyIncidentInventory(factory,streamId,true).ReadWithinAsync(db,now,ct);
        // Hash every field in fixed order, with row ordering independent of SQL retrieval order.
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            rows.OrderBy(x=>x.Id).Select(x=>new{x.Id,x.CorrelationId,x.Sender,x.Recipient,x.Kind,x.Content,x.CreatedUtc}).ToArray())));
        return new(streamId,now,malformed?"INCOMPLETE":inventory.Integrity,digest,notices,receipts,resolutions,
            inventory.ValidTransitions,inventory.OpenIncidents.Length,inventory.ResolvedIncidents.Length);
    }
    private static bool ValidRoute(RacAgentMessageRecord row)=>row.Kind switch
    {
        "CustodyNotice"=>row.Sender=="research-custody-monitor" && row.Recipient is ("ana" or "carlos"),
        "CustodyReceipt"=>row.Sender=="research-custody-reader" && row.Recipient is ("ana" or "carlos"),
        "CustodyResolution"=>row.Sender=="research-custody-human" && row.Recipient=="research-custody-audit",
        _=>false
    };
}
