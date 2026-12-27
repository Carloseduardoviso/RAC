using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;
using static RAC.Api.Security.RacAgentDelegationPreflight;

namespace RAC.Api.Security;

// Read-only authenticated preflight, not a permission issuer or delegation executor.
// A successful result only permits submission for independent risk review.
public sealed class RacAgentDelegationBinding(IDbContextFactory<RacDbContext> factory,TimeProvider clock)
{
    public async Task<Result> ValidateAsync(ClaimsPrincipal principal,Proposal proposal,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var now=clock.GetUtcNow();
        var preflight=Evaluate(proposal,now);
        if(!preflight.CanSubmitForReview)return preflight;
        var identities=principal.Identities.Where(x=>x.IsAuthenticated&&x.AuthenticationType==RacAgentAuthentication.Scheme).ToArray();
        if(identities.Length!=1)return new("REQUESTER_MISMATCH",false);
        var identity=identities[0];
        if(!ClaimEquals(identity,"rac_agent_id",proposal.Requester.Id)||
           !ClaimEquals(identity,ClaimTypes.NameIdentifier,proposal.Requester.Id)||
           !ClaimEquals(identity,ClaimTypes.Role,proposal.Requester.Role)||
           !ClaimEquals(identity,"rac_agent_authenticated","true")||
           !identity.HasClaim("rac_agent_capability",proposal.Capability))
            return new("REQUESTER_MISMATCH",false);
        // The claim is emitted by the authenticated bearer handler from the
        // precise credential row. Another credential for the same agent must
        // never substitute for a revoked, expired, or mismatched caller.
        var credentialClaims=identity.FindAll("rac_agent_credential_id").ToArray();
        if(credentialClaims.Length!=1||!CanonicalGuid(credentialClaims[0].Value,out var credentialId))
            return new("REQUESTER_CREDENTIAL_INVALID",false);
        if(!CanonicalGuid(proposal.TaskId,out var taskId)||!CanonicalGuid(proposal.ScopeId,out var scopeId))
            return new("TASK_SCOPE_MISMATCH",false);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        async Task<string?> RequesterCredentialFailureAsync()
        {
            ct.ThrowIfCancellationRequested();
            var credential=await db.AgentCredentials.AsNoTracking().Where(x=>x.Id==credentialId)
                .Select(x=>new{x.AgentId,x.RevokedUtc,x.ExpiresUtc}).SingleOrDefaultAsync(ct);
            if(credential is null||credential.AgentId!=proposal.Requester.Id||
               credential.RevokedUtc is not null||credential.ExpiresUtc<=clock.GetUtcNow())
                return "REQUESTER_CREDENTIAL_INVALID";
            if(credential.ExpiresUtc<proposal.ExpiresAt)return "SCOPE_EXCEEDS_ACTIVE_LEASE";
            return null;
        }
        if(await RequesterCredentialFailureAsync() is string initialFailure)
            return new(initialFailure,false);
        var task=await db.AgentTasks.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==taskId,ct);
        if(task is null||task.Status!="Pending"||task.Leader!=proposal.Requester.Id||
           task.Specialist!=proposal.Recipient.Id||task.Description!="COLLECTIVE_REVIEW:"+scopeId.ToString("D")||
           !await db.CollectiveMemory.AsNoTracking().AnyAsync(x=>x.Id==scopeId,ct))
            return new("TASK_SCOPE_MISMATCH",false);
        foreach(var agent in new[]{proposal.Requester,proposal.Recipient,proposal.RiskReviewer})
        {
            var member=await db.OrganizationMembers.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==agent.Id,ct);
            var latest=await db.OrganizationLifecycle.AsNoTracking().Where(x=>x.MemberId==agent.Id)
                .OrderByDescending(x=>x.Id).FirstOrDefaultAsync(ct);
            var expiry=RacAgentHomologationStore.ParseExpiry(latest);
            if(member is null||member.Id!=agent.Id||member.Role!=agent.Role||member.State!="ACTIVE"||
               expiry is null||expiry<proposal.ExpiresAt||
               (agent.Id!=proposal.Requester.Id&&
                !await db.AgentCredentials.AsNoTracking().AnyAsync(x=>x.AgentId==agent.Id&&x.RevokedUtc==null&&x.ExpiresUtc>=proposal.ExpiresAt,ct)))
                return new("SCOPE_EXCEEDS_ACTIVE_LEASE",false);
        }
        if(proposal.ExpiresAt<=clock.GetUtcNow())return new("EXPIRED",false);
        // The serializable snapshot covers the task, members and leases;
        // recheck the exact caller credential and wall-clock expiry before
        // returning the advisory result. No credential hash is materialized.
        if(await RequesterCredentialFailureAsync() is string publicationFailure)
            return new(publicationFailure,false);
        if(proposal.ExpiresAt<=clock.GetUtcNow())return new("EXPIRED",false);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return preflight;
    }

    private static bool ClaimEquals(ClaimsIdentity identity,string type,string expected)
    {
        var claims=identity.FindAll(type).ToArray();
        return claims.Length==1&&claims[0].Value==expected;
    }
    private static bool CanonicalGuid(string value,out Guid id)
        =>Guid.TryParseExact(value,"D",out id)&&id!=Guid.Empty&&id.ToString("D")==value;
}
