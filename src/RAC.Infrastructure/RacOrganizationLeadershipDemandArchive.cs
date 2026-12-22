using Microsoft.EntityFrameworkCore;
using RAC.Domain;

namespace RAC.Infrastructure;

// Explicit offline/isolated evidence archival path. Not registered as a worker
// or exposed as an API. No provisioning, permissions or financial changes.
public sealed class RacOrganizationLeadershipDemandArchive(IDbContextFactory<RacDbContext> factory)
{
    public sealed record Receipt(string EvidenceSha256,bool Created)
    {
        public bool RegistrationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public async Task<Receipt> RecordAsync(int maxDirectReports,int maxOutstandingTasks,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Leadership evidence lock unavailable', 1;",ct);
        var (snapshot,json)=await RacOrganizationLeadershipDemandReader.ReadWithinTransactionAsync(db,maxDirectReports,maxOutstandingTasks,ct);
        var previous=await db.OrganizationLeadershipDemandEvidence.AsNoTracking().SingleOrDefaultAsync(x=>x.EvidenceSha256==snapshot.EvidenceSha256,ct);
        if(previous is not null)
        {
            if(previous.EvidenceJson!=json)throw new InvalidOperationException("Conflicting leadership evidence digest.");
            await tx.CommitAsync(ct);
            return new(snapshot.EvidenceSha256,false);
        }
        db.OrganizationLeadershipDemandEvidence.Add(new RacOrganizationLeadershipDemandEvidence{
            EvidenceSha256=snapshot.EvidenceSha256,EvidenceJson=json,RecordedUtc=DateTimeOffset.UtcNow});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(snapshot.EvidenceSha256,true);
    }
}
