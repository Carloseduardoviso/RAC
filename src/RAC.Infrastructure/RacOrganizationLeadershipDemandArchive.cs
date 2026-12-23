using System.Data;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;

namespace RAC.Infrastructure;

// Explicit evidence capture only; no worker, proposal, registration,
// approval, credential, reservation or financial change.
public sealed class RacOrganizationLeadershipDemandArchive(IDbContextFactory<RacDbContext> factory)
{
    private const int MaxOwnerSourceRows=500;
    private const int MaxOwnerReceipts=500;
    private const int MaxOwnerPayloadBytes=256*1024;
    private const string ArchiveMigration="20261222181839_OrganizationLeadershipDemandEvidence";
    public sealed record Receipt(string EvidenceSha256,bool Created)
    {
        public bool RegistrationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }
    public sealed record OwnerReceipt(string EvidenceSha256,bool Created,int LeaderCount,long OutstandingTaskCount,int OverloadedLeaderCount);

    // Historical isolated caller retained; no operational gate is changed.
    public async Task<Receipt> RecordAsync(int maxDirectReports,int maxOutstandingTasks,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await AcquireLockAsync(db,ct);
        var (receipt,_)=await CaptureWithinTransactionAsync(db,maxDirectReports,maxOutstandingTasks,false,ct);
        await tx.CommitAsync(ct);
        return receipt;
    }

    // Session-authenticated manual capture. The requester is revalidated but
    // the existing archive does not record an actor; no proof of custody,
    // independent approval or availability is inferred from the digest.
    public async Task<OwnerReceipt> RecordForOwnerAsync(ClaimsPrincipal principal,int maxDirectReports,int maxOutstandingTasks,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(maxDirectReports is <1 or >1000||maxOutstandingTasks is <1 or >1000)
            throw new ArgumentOutOfRangeException(nameof(maxDirectReports));
        var owner=RacBrainDepartmentGraphReader.RequirePrincipal(principal);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,DateTimeOffset.UtcNow,ct);
        await AcquireLockAsync(db,ct);
        var applied=await db.Database.GetAppliedMigrationsAsync(ct);
        if(!applied.Contains(ArchiveMigration,StringComparer.Ordinal))
            throw new InvalidOperationException("Leadership evidence archive unavailable.");
        var (receipt,snapshot)=await CaptureWithinTransactionAsync(db,maxDirectReports,maxOutstandingTasks,true,ct);
        await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return new(receipt.EvidenceSha256,receipt.Created,snapshot.Leaders.Count,
            snapshot.Leaders.Sum(x=>x.OutstandingTasks),snapshot.Leaders.Count(x=>x.DirectReportLimitExceeded||x.TaskLimitExceeded));
    }

    private static Task AcquireLockAsync(RacDbContext db,CancellationToken ct)
        =>db.Database.ExecuteSqlRawAsync(
            "DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Leadership evidence lock unavailable', 1;",ct);

    private static async Task<(Receipt Receipt,RacOrganizationLeadershipDemandReader.Snapshot Snapshot)> CaptureWithinTransactionAsync(
        RacDbContext db,int maxDirectReports,int maxOutstandingTasks,bool boundOwner,CancellationToken ct)
    {
        var (snapshot,json)=await RacOrganizationLeadershipDemandReader.ReadWithinTransactionAsync(
            db,maxDirectReports,maxOutstandingTasks,ct,boundOwner?MaxOwnerSourceRows:null);
        if(boundOwner&&Encoding.UTF8.GetByteCount(json)>MaxOwnerPayloadBytes)
            throw new InvalidOperationException("Leadership evidence payload exceeds capacity.");
        var population=boundOwner?await db.OrganizationLeadershipDemandEvidence.Take(MaxOwnerReceipts+1).CountAsync(ct):0;
        if(boundOwner&&population>MaxOwnerReceipts)
            throw new InvalidOperationException("Leadership evidence archive exceeds capacity.");

        var query=db.OrganizationLeadershipDemandEvidence.AsNoTracking().Where(x=>x.EvidenceSha256==snapshot.EvidenceSha256);
        // Refuse oversized historic payload before materialization. Exact
        // canonical equality then verifies stored bytes without exposing them.
        var previous=await query.Select(x=>new{
            x.EvidenceSha256,x.RecordedUtc,
            EvidenceJson=!boundOwner||EF.Functions.DataLength(x.EvidenceJson)<=MaxOwnerPayloadBytes*2?x.EvidenceJson:""
        }).SingleOrDefaultAsync(ct);
        var now=DateTimeOffset.UtcNow;
        if(previous is not null)
        {
            if(previous.EvidenceSha256!=snapshot.EvidenceSha256||previous.EvidenceJson!=json||previous.RecordedUtc==default||
                previous.RecordedUtc.Offset!=TimeSpan.Zero||previous.RecordedUtc>now)
                throw new InvalidOperationException("Conflicting leadership evidence digest.");
            return (new(snapshot.EvidenceSha256,false),snapshot);
        }
        if(boundOwner&&population>=MaxOwnerReceipts)
            throw new InvalidOperationException("Leadership evidence archive exceeds capacity.");
        db.OrganizationLeadershipDemandEvidence.Add(new RacOrganizationLeadershipDemandEvidence{
            EvidenceSha256=snapshot.EvidenceSha256,EvidenceJson=json,RecordedUtc=now});
        await db.SaveChangesAsync(ct);
        return (new(snapshot.EvidenceSha256,true),snapshot);
    }
}
