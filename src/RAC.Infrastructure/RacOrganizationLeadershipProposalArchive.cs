using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using RAC.Domain;

namespace RAC.Infrastructure;

// Optional isolated evidence capture. No worker or API registration, no
// provisioning side effect, no approval, no credential or reservation.
public sealed class RacOrganizationLeadershipProposalArchive(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Receipt(RacOrganizationLeadershipProposalReader.Proposal Proposal,bool Created);

    private const string ProposalMigration="20261222192054_OrganizationLeadershipProposalEvidence";
    private const string DemandMigration="20261222181839_OrganizationLeadershipDemandEvidence";
    private const string DepartmentMigration="20261222182415_OrganizationDepartmentRegistry";
    private const int MaxOwnerReceipts=500;
    private const int MaxOwnerPayloadBytes=64*1024;

    public async Task<Receipt> RecordAsync(RacOrganizationLeadershipProposalReader.Request request,CancellationToken ct)
    {
        RacOrganizationLeadershipProposalReader.ValidateRequest(request);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await AcquireLockAsync(db,ct);
        var receipt=await CaptureWithinTransactionAsync(db,request,false,ct);
        await tx.CommitAsync(ct);
        return receipt;
    }

    public async Task<Receipt> RecordForOwnerAsync(ClaimsPrincipal principal,
        RacOrganizationLeadershipProposalReader.Request request,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        RacOrganizationLeadershipProposalReader.ValidateRequest(request);
        if(request.MaxDirectReports is <1 or >1000||request.MaxOutstandingTasks is <1 or >1000)
            throw new ArgumentOutOfRangeException(nameof(request));
        var owner=RacBrainDepartmentGraphReader.RequirePrincipal(principal);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,DateTimeOffset.UtcNow,ct);
        await AcquireLockAsync(db,ct);
        var applied=await db.Database.GetAppliedMigrationsAsync(ct);
        if(!applied.Contains(ProposalMigration,StringComparer.Ordinal)||!applied.Contains(DemandMigration,StringComparer.Ordinal)||
            !applied.Contains(DepartmentMigration,StringComparer.Ordinal))
            throw new InvalidOperationException("Leadership proposal archive unavailable.");
        var receipt=await CaptureWithinTransactionAsync(db,request,true,ct);
        // No proof of independent custody/approval is inferred; revalidate the
        // authenticated requester before committing even the archive-only write.
        await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return receipt;
    }

    private static Task AcquireLockAsync(RacDbContext db,CancellationToken ct)
        =>db.Database.ExecuteSqlRawAsync(
            "DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Leadership proposal lock unavailable', 1;",ct);

    private static async Task<Receipt> CaptureWithinTransactionAsync(RacDbContext db,
        RacOrganizationLeadershipProposalReader.Request request,bool boundOwner,CancellationToken ct)
    {
        // Revalidate demand, competency and hierarchy before looking for a prior
        // receipt: archived stale evidence is historical, not ongoing approval.
        var (proposal,json)=await RacOrganizationLeadershipProposalReader.ReadWithinTransactionAsync(db,request,ct,boundOwner);
        var population=boundOwner?await db.OrganizationLeadershipProposalEvidence.Take(MaxOwnerReceipts+1).CountAsync(ct):0;
        if(boundOwner&&population>MaxOwnerReceipts)
            throw new InvalidOperationException("Leadership proposal archive exceeds capacity.");
        var previous=await db.OrganizationLeadershipProposalEvidence.AsNoTracking()
            .Where(x=>x.ProposalSha256==proposal.ProposalSha256)
            .Select(x=>new{x.ProposalSha256,x.DemandEvidenceSha256,x.ProposedMemberId,x.State,x.RecordedUtc,
                EvidenceJson=!boundOwner||EF.Functions.DataLength(x.EvidenceJson)<=2*MaxOwnerPayloadBytes?x.EvidenceJson:""})
            .SingleOrDefaultAsync(ct);
        // A proposal receipt cannot precede the demand archive it binds.
        // Re-read just the timestamp, still under the same transaction.
        var sourceRecorded=boundOwner?await db.OrganizationLeadershipDemandEvidence.AsNoTracking()
            .Where(x=>x.EvidenceSha256==proposal.DemandEvidenceSha256)
            .Select(x=>(DateTimeOffset?)x.RecordedUtc).SingleOrDefaultAsync(ct):null;
        var now=DateTimeOffset.UtcNow;
        if(boundOwner&&(sourceRecorded is null||sourceRecorded>now))
            throw new InvalidOperationException("Leadership demand archive time unavailable.");
        if(previous is not null)
        {
            if(previous.ProposalSha256!=proposal.ProposalSha256||previous.DemandEvidenceSha256!=proposal.DemandEvidenceSha256||
                previous.ProposedMemberId!=proposal.Id||previous.State!=proposal.State||previous.EvidenceJson!=json||
                previous.RecordedUtc>now||boundOwner&&(previous.RecordedUtc==default||previous.RecordedUtc.Offset!=TimeSpan.Zero||previous.RecordedUtc<sourceRecorded))
                throw new InvalidOperationException("Conflicting archived leadership proposal.");
            return new(proposal,false);
        }
        if(boundOwner&&population>=MaxOwnerReceipts)
            throw new InvalidOperationException("Leadership proposal archive exceeds capacity.");
        db.OrganizationLeadershipProposalEvidence.Add(new RacOrganizationLeadershipProposalEvidence{
            ProposalSha256=proposal.ProposalSha256,DemandEvidenceSha256=proposal.DemandEvidenceSha256,
            ProposedMemberId=proposal.Id,State=proposal.State,EvidenceJson=json,RecordedUtc=now});
        await db.SaveChangesAsync(ct);
        return new(proposal,true);
    }
}