using System.Data;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api.Security;

/// <summary>Read-only, current owner-session verification for checklist publication.
/// Uses existing authentication tables/permissions; never creates or modifies a session.</summary>
public interface IRacAnaChecklistSessionVerifier
{
    Task<bool> IsCurrentAsync(ClaimsPrincipal principal,CancellationToken ct);
}

internal sealed class RacAnaChecklistSessionVerifier(IDbContextFactory<RacDbContext> factory):IRacAnaChecklistSessionVerifier
{
    internal sealed record OwnerProof(Guid OwnerId,Guid SessionId,string Name);
    private static string? Single(ClaimsIdentity identity,string type)
    {
        var claims=identity.FindAll(type).Take(2).ToArray();
        return claims.Length==1?claims[0].Value:null;
    }
    private static bool CanonicalGuid(string? value,out Guid id)=>
        Guid.TryParseExact(value,"D",out id)&&id!=Guid.Empty&&value==id.ToString("D");
    internal static OwnerProof? ExactOwner(ClaimsPrincipal principal)
    {
        var identities=principal.Identities.Take(2).ToArray();
        if(identities.Length!=1||!identities[0].IsAuthenticated||identities[0].AuthenticationType!=RacAuthentication.Scheme)return null;
        var identity=identities[0];var name=Single(identity,ClaimTypes.Name);
        var version=Single(identity,"rac:password-version");
        Span<byte> fingerprint=stackalloc byte[32];
        if(!CanonicalGuid(Single(identity,ClaimTypes.NameIdentifier),out var owner)||
           !CanonicalGuid(Single(identity,"rac:session-id"),out var session)||
           Single(identity,ClaimTypes.Role)!=RacRoles.Administrator||
           name is not {Length:>0 and <=256}||string.IsNullOrWhiteSpace(name)||name!=identity.Name||
           version is not {Length:44}||!Convert.TryFromBase64String(version,fingerprint,out var written)||
           written!=32||Convert.ToBase64String(fingerprint)!=version)return null;
        return new(owner,session,name);
    }

    public async Task<bool> IsCurrentAsync(ClaimsPrincipal principal,CancellationToken ct)
    {
        var proof=ExactOwner(principal);
        if(proof is null)return false;
        await using var db=await factory.CreateDbContextAsync(ct);
        if(db.Database.CurrentTransaction is not null||db.ChangeTracker.Entries().Any())
            throw new InvalidOperationException("Fresh owner-session context required.");

        // One query binds the session to this immutable owner ID. No entity tracking,
        // no save, no model network call and no lock held across actual inference.
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var row=await (from session in db.UserSessions.AsNoTracking()
                       join user in db.Users.AsNoTracking() on session.UserId equals user.Id
                       where session.Id==proof.SessionId&&user.Id==proof.OwnerId
                       select new{user.Enabled,user.Role,user.UserName,user.PasswordHash,session.ExpiresUtc})
            .SingleOrDefaultAsync(ct);
        ct.ThrowIfCancellationRequested();
        var current=row is not null&&row.Enabled&&row.Role==RacRoles.Administrator&&
            row.UserName==proof.Name&&row.ExpiresUtc>DateTimeOffset.UtcNow&&
            RacAuthentication.MatchesPasswordVersion(principal,row.PasswordHash);
        await tx.CommitAsync(ct);
        ct.ThrowIfCancellationRequested();
        return current&&row!.ExpiresUtc>DateTimeOffset.UtcNow;
    }
}
