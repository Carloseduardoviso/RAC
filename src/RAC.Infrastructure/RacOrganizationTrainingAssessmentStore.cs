using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace RAC.Infrastructure;

// Authenticated declarative audit; does not independently verify the evidence,
// mark anyone qualified, change permissions or activate a worker.
public sealed class RacOrganizationTrainingAssessmentStore(IDbContextFactory<RacDbContext> factory,TimeProvider clock)
{
    public const int MaxDeclarationsPerPlan=100;
    private const string RegistryMigration="20261202004816_OrganizationRegistry";
    private const string AssessmentMigration="20261222184309_OrganizationTrainingAssessmentAudit";
    public sealed record Receipt(string AssessmentSha256,bool Created,string AssessmentStatus)
    {
        public string VerificationStatus=>"DECLARED_UNVERIFIED";
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    // Historical isolated caller; the HTTP intake must use the distinct
    // session-authenticated entry point below.
    public Task<Receipt> RecordAsync(ClaimsPrincipal principal,string memberId,
        IReadOnlyList<RacOrganizationTrainingPolicy.Observation> observations,CancellationToken ct)
        =>RecordCoreAsync(principal,memberId,null,observations,ct);

    public Task<Receipt> RecordForSessionAsync(ClaimsPrincipal principal,string memberId,string expectedPlanId,
        IReadOnlyList<RacOrganizationTrainingPolicy.Observation> observations,CancellationToken ct)
    {
        if(expectedPlanId is not {Length:64}||!expectedPlanId.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9'))
            throw new ArgumentException("Canonical training plan required.");
        return RecordCoreAsync(principal,memberId,expectedPlanId,observations,ct);
    }

    private async Task<Receipt> RecordCoreAsync(ClaimsPrincipal principal,string memberId,string? expectedPlanId,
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
        Guid? sessionId=null;
        byte[]? passwordVersion=null;
        if(expectedPlanId is not null)
        {
            var sessions=identity.FindAll("rac:session-id").ToArray();
            var versions=identity.FindAll("rac:password-version").ToArray();
            var names=identity.FindAll(ClaimTypes.Name).ToArray();
            if(principal.Identities.Count()!=1||identity.AuthenticationType!="RacSession"||sessions.Length!=1||
                !Guid.TryParse(sessions[0].Value,out var session)||session==Guid.Empty||names.Length!=1||
                versions.Length!=1||versions[0].Value.Length!=44||observations.Count>7)
                throw new UnauthorizedAccessException("Authenticated human reviewer required.");
            passwordVersion=new byte[32];
            if(!Convert.TryFromBase64String(versions[0].Value,passwordVersion,out var len)||len!=32)
                throw new UnauthorizedAccessException("Authenticated human reviewer required.");
            sessionId=session;
        }

        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_ORGANIZATION_PROVISIONING', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Training assessment lock unavailable', 1;",ct);
        if(sessionId is not Guid)
        {
            var user=await db.Users.AsNoTracking().Where(x=>x.Id==actor)
                .Select(x=>new{x.Enabled,x.Role,x.UserName}).SingleOrDefaultAsync(ct);
            if(user is null||!user.Enabled||user.Role!=roles[0].Value||!string.Equals(user.UserName,identity.Name,StringComparison.Ordinal))
                throw new UnauthorizedAccessException("Reviewer account changed or disabled.");
        }
        if(sessionId is Guid activeSession)
        {
            await RequireActiveSessionAsync(db,actor,activeSession,identity,passwordVersion!,clock.GetUtcNow(),ct);
            // Human accounts cannot stand in for the selected member or a
            // registered agent identity. This is distinct identity, NOT
            // independent-review or provenance authentication.
            if(string.Equals(identity.Name,memberId,StringComparison.OrdinalIgnoreCase)||
                await db.OrganizationMembers.AsNoTracking().AnyAsync(x=>x.Id==actor.ToString("D"),ct))
                throw new UnauthorizedAccessException("Distinct human reviewer required.");
            var applied=await db.Database.GetAppliedMigrationsAsync(ct);
            if(!applied.Contains(RegistryMigration,StringComparer.Ordinal)||!applied.Contains(AssessmentMigration,StringComparer.Ordinal))
                throw new InvalidOperationException("Training assessment schema unavailable.");
        }
        var member=await db.OrganizationMembers.AsNoTracking().Where(x=>x.Id==memberId)
            .Select(x=>new{x.Id,x.Role,x.State}).SingleOrDefaultAsync(ct);
        if(member is null||member.Id!=memberId)
        {
            if(sessionId.HasValue)throw new UnauthorizedAccessException("Training plan unavailable.");
            throw new InvalidOperationException("Unknown member.");
        }
        RacOrganizationTrainingPolicy.Plan plan;
        try{plan=RacOrganizationTrainingPolicy.Create(member.Id,member.Role);}
        catch(ArgumentException ex) when(sessionId.HasValue){throw new InvalidOperationException("Training plan unavailable.",ex);}
        var now=clock.GetUtcNow();
        RacOrganizationTrainingAssessmentRecord[]? currentDeclarations=null;
        if(sessionId.HasValue)
        {
            if(plan.PlanId!=expectedPlanId||plan.Status!="TRAINING_REQUIRED"||
                member.State is not ("REGISTERED" or "PENDING_HOMOLOGATION" or "ACTIVE" or "DRAINING"))
                throw new UnauthorizedAccessException("Training plan unavailable.");
            if(RacOrganizationTrainingPolicy.Assess(plan,observations,now).Status is "INVALID_PLAN" or "INVALID_EVIDENCE")
                throw new ArgumentException("Invalid training declaration.");
            // The authenticated intake must never accept a known simulation as
            // practical evidence. Existing V1 audit rows and structural reads
            // are unchanged; an unknown digest still proves no origin.
            if(RacCompetencyTrainingReview.ContainsKnownSimulationArtifact(plan,observations))
                throw new ArgumentException("Invalid training declaration.");
            // Preserve the bounded owner practice reader's invariant. All
            // current declarations must be intact before any new write/token.
            currentDeclarations=await db.OrganizationTrainingAssessments.AsNoTracking()
                .Where(x=>x.MemberId==member.Id&&x.PlanId==plan.PlanId)
                .OrderBy(x=>x.AssessmentSha256).Take(MaxDeclarationsPerPlan+1)
                .Select(x=>new RacOrganizationTrainingAssessmentRecord{
                    AssessmentSha256=x.AssessmentSha256,MemberId=x.MemberId,PlanId=x.PlanId,
                    SubmittedById=x.SubmittedById,AssessmentStatus=x.AssessmentStatus,VerificationStatus=x.VerificationStatus,
                    RecordedUtc=x.RecordedUtc,EvidenceJson=EF.Functions.DataLength(x.EvidenceJson)<=RacOrganizationTrainingDeclarationIntegrity.MaxJsonChars*2
                        ?x.EvidenceJson:""
                }).ToArrayAsync(ct);
            if(currentDeclarations.Length>MaxDeclarationsPerPlan||
                currentDeclarations.Any(x=>!RacOrganizationTrainingDeclarationIntegrity.Inspect(plan,x,now).DeclarationIntegrityVerified)||
                currentDeclarations.Select(x=>x.AssessmentSha256).Distinct(StringComparer.Ordinal).Count()!=currentDeclarations.Length)
                throw new InvalidOperationException("Training declaration scope unavailable.");
        }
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
            if(sessionId is Guid repeatSession)
                await RequireActiveSessionAsync(db,actor,repeatSession,identity,passwordVersion!,clock.GetUtcNow(),ct);
            ct.ThrowIfCancellationRequested();
            await tx.CommitAsync(ct);
            return new(hash,false,canonical.AssessmentStatus);
        }
        if(currentDeclarations?.Length>=MaxDeclarationsPerPlan)
            throw new InvalidOperationException("Training declaration capacity exceeded.");
        db.OrganizationTrainingAssessments.Add(new RacOrganizationTrainingAssessmentRecord{
            AssessmentSha256=hash,MemberId=member.Id,PlanId=plan.PlanId,SubmittedById=actor,
            AssessmentStatus=canonical.AssessmentStatus,VerificationStatus="DECLARED_UNVERIFIED",EvidenceJson=json,RecordedUtc=now});
        await db.SaveChangesAsync(ct);
        if(sessionId is Guid committedSession)
            await RequireActiveSessionAsync(db,actor,committedSession,identity,passwordVersion!,clock.GetUtcNow(),ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return new(hash,true,canonical.AssessmentStatus);
    }

    private static async Task RequireActiveSessionAsync(RacDbContext db,Guid actor,Guid sessionId,
        ClaimsIdentity identity,byte[] passwordVersion,DateTimeOffset now,CancellationToken ct)
    {
        var user=await db.Users.AsNoTracking().Where(x=>x.Id==actor)
            .Select(x=>new{x.Enabled,x.Role,x.UserName,x.PasswordHash}).SingleOrDefaultAsync(ct);
        if(user is null||!user.Enabled||user.Role!=identity.FindFirst(ClaimTypes.Role)?.Value||
            user.UserName!=identity.Name||!CryptographicOperations.FixedTimeEquals(passwordVersion,
                SHA256.HashData(Encoding.UTF8.GetBytes(user.PasswordHash)))||
            !await db.UserSessions.AsNoTracking().AnyAsync(x=>x.Id==sessionId&&x.UserId==actor&&x.ExpiresUtc>now,ct))
            throw new UnauthorizedAccessException("Active human reviewer session required.");
    }
}
