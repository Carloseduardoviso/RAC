using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using System.Security.Claims;

namespace RAC.Infrastructure;

// Authenticated declarative audit; does not independently verify the evidence,
// mark anyone qualified, change permissions or activate a worker.
public sealed class RacOrganizationTrainingAssessmentStore(IDbContextFactory<RacDbContext> factory,TimeProvider clock)
{
    public sealed record Receipt(string AssessmentSha256,bool Created,string AssessmentStatus)
    {
        public string VerificationStatus=>"DECLARED_UNVERIFIED";
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public async Task<Receipt> RecordAsync(ClaimsPrincipal principal,string memberId,
        IReadOnlyList<RacOrganizationTrainingPolicy.Observation> observations,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        if(observations is null||observations.Count==0)throw new ArgumentException("Training evidence required.");
        var identities=principal.Identities.Where(x=>x.IsAuthenticated).ToArray();
        if(identities.Length!=1)throw new UnauthorizedAccessException("Authenticated reviewer required.");
        var identity=identities[0];
        var ids=identity.FindAll(ClaimTypes.NameIdentifier).ToArray();var roles=identity.FindAll(ClaimTypes.Role).ToArray();
        if(ids.Length!=1||roles.Length!=1||!Guid.TryParse(ids[0].Value,out var actor)||actor==Guid.Empty||
            roles[0].Value is not (RacRoles.Administrator or RacRoles.RiskReviewer))
            throw new UnauthorizedAccessException("Training review role required.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Training assessment lock unavailable', 1;",ct);
        var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==actor,ct);
        if(user is null||!user.Enabled||user.Role!=roles[0].Value||!string.Equals(user.UserName,identity.Name,StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Reviewer account changed or disabled.");
        var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memberId,ct);
        if(member is null||member.Id!=memberId)throw new InvalidOperationException("Unknown member.");
        var plan=RacOrganizationTrainingPolicy.Create(member.Id,member.Role);
        var now=clock.GetUtcNow();
        var canonical=RacOrganizationTrainingDeclarationIntegrity.Create(plan,actor,observations,now);
        var hash=canonical.AssessmentSha256;
        var json=canonical.EvidenceJson;
        // Do not materialize an oversized, potentially inconsistent legacy row.
        var existing=await db.OrganizationTrainingAssessments.AsNoTracking()
            .Where(x=>x.AssessmentSha256==hash)
            .Select(x=>new RacOrganizationTrainingAssessmentRecord {
                AssessmentSha256=x.AssessmentSha256,MemberId=x.MemberId,PlanId=x.PlanId,
                SubmittedById=x.SubmittedById,AssessmentStatus=x.AssessmentStatus,
                VerificationStatus=x.VerificationStatus,RecordedUtc=x.RecordedUtc,
                EvidenceJson=EF.Functions.DataLength(x.EvidenceJson)<=RacOrganizationTrainingDeclarationIntegrity.MaxJsonChars*2
                    ?x.EvidenceJson:""
            }).SingleOrDefaultAsync(ct);
        if(existing is not null)
        {
            // Idempotency requires the persisted envelope AND all bound metadata
            // to be coherent. The original recorded time may precede this retry.
            if(existing.AssessmentSha256!=hash||existing.EvidenceJson!=json||
                existing.AssessmentStatus!=canonical.AssessmentStatus||existing.SubmittedById!=actor||
                !RacOrganizationTrainingDeclarationIntegrity.Inspect(plan,existing,now).DeclarationIntegrityVerified)
                throw new InvalidOperationException("Training evidence conflict.");
            await tx.CommitAsync(ct);
            return new(hash,false,canonical.AssessmentStatus);
        }
        db.OrganizationTrainingAssessments.Add(new RacOrganizationTrainingAssessmentRecord{
            AssessmentSha256=hash,MemberId=member.Id,PlanId=plan.PlanId,SubmittedById=actor,
            AssessmentStatus=canonical.AssessmentStatus,VerificationStatus="DECLARED_UNVERIFIED",EvidenceJson=json,RecordedUtc=now});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(hash,true,canonical.AssessmentStatus);
    }
}
