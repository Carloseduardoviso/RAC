using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace RAC.Infrastructure;

// Shared guard only for externally authenticated leadership memory reads.
// Internal executor and recovery paths retain their existing independent gates.
internal static class RacAgentMemoryCredentialFence
{
    internal static bool IsLeadership(string memberId,string role)=>
        (memberId,role) is (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK"));

    // All reads share the same serializable snapshot. The credential row ID
    // comes from real bearer authentication; another valid credential belonging
    // to the same agent cannot substitute. A wall-clock expiry is rechecked
    // after the metadata read (including time spent waiting for SQL).
    internal static async Task RequireAsync(RacDbContext db,string memberId,string role,Guid credentialId,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(db.Database.CurrentTransaction is null||db.Database.CurrentTransaction.GetDbTransaction().IsolationLevel!=System.Data.IsolationLevel.Serializable||
            credentialId==Guid.Empty||!IsLeadership(memberId,role))
            throw new UnauthorizedAccessException("Active leadership credential required.");
        var member=await db.OrganizationMembers.AsNoTracking().Where(x=>x.Id==memberId)
            .Select(x=>new{x.Id,x.Role,x.State}).SingleOrDefaultAsync(ct);
        var credential=await db.AgentCredentials.AsNoTracking().Where(x=>x.Id==credentialId)
            .Select(x=>new{x.AgentId,x.RevokedUtc,x.ExpiresUtc}).SingleOrDefaultAsync(ct);
        var latest=await db.OrganizationLifecycle.AsNoTracking().Where(x=>x.MemberId==memberId)
            .OrderByDescending(x=>x.Id).FirstOrDefaultAsync(ct);
        var expiry=RacAgentHomologationStore.ParseExpiry(latest);
        var now=DateTimeOffset.UtcNow;
        if(member is null||member.Id!=memberId||member.Role!=role||member.State!="ACTIVE"||
            credential is null||credential.AgentId!=memberId||credential.RevokedUtc is not null||
            credential.ExpiresUtc<=now||latest?.MemberId!=memberId||expiry is null||expiry<=now)
            throw new UnauthorizedAccessException("Active leadership credential required.");
    }
}
