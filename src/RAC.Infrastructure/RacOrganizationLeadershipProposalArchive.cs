using Microsoft.EntityFrameworkCore;
using RAC.Domain;

namespace RAC.Infrastructure;

// Optional isolated evidence capture. No worker or API registration, no
// provisioning side effect, no approval, no credential or reservation.
public sealed class RacOrganizationLeadershipProposalArchive(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Receipt(RacOrganizationLeadershipProposalReader.Proposal Proposal,bool Created);

    public async Task<Receipt> RecordAsync(RacOrganizationLeadershipProposalReader.Request request,CancellationToken ct)
    {
        RacOrganizationLeadershipProposalReader.ValidateRequest(request);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Leadership proposal lock unavailable', 1;",ct);

        // Revalidate demand, competency and hierarchy before looking for a prior
        // receipt: archived stale evidence is historical, not ongoing approval.
        var (proposal,json)=await RacOrganizationLeadershipProposalReader.ReadWithinTransactionAsync(db,request,ct);
        var previous=await db.OrganizationLeadershipProposalEvidence.AsNoTracking()
            .SingleOrDefaultAsync(x=>x.ProposalSha256==proposal.ProposalSha256,ct);
        var now=DateTimeOffset.UtcNow;
        if(previous is not null)
        {
            if(previous.ProposalSha256!=proposal.ProposalSha256||previous.DemandEvidenceSha256!=proposal.DemandEvidenceSha256||
                previous.ProposedMemberId!=proposal.Id||previous.State!=proposal.State||previous.EvidenceJson!=json||
                previous.RecordedUtc>now)
                throw new InvalidOperationException("Conflicting archived leadership proposal.");
            await tx.CommitAsync(ct);
            return new(proposal,false);
        }
        db.OrganizationLeadershipProposalEvidence.Add(new RacOrganizationLeadershipProposalEvidence{
            ProposalSha256=proposal.ProposalSha256,DemandEvidenceSha256=proposal.DemandEvidenceSha256,
            ProposedMemberId=proposal.Id,State=proposal.State,EvidenceJson=json,RecordedUtc=now});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(proposal,true);
    }
}
