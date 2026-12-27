using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;

namespace RAC.Infrastructure;

public sealed class RacAgentCredentialStore(IDbContextFactory<RacDbContext> factory)
{
    public sealed record IssuedCredential(Guid Id, string AgentId, string Token, DateTimeOffset CreatedUtc, DateTimeOffset ExpiresUtc);
    public sealed record AuthenticatedAgent(string Id, string Name, string Role, Guid CredentialId);

    public async Task<IssuedCredential> IssueAsync(string agentId, int lifetimeDays, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(agentId) || agentId.Length > 80)
            throw new ArgumentException("Invalid agent identifier.", nameof(agentId));
        if (lifetimeDays is < 1 or > 90)
            throw new ArgumentOutOfRangeException(nameof(lifetimeDays), "Credential lifetime must be between 1 and 90 days.");

        var secret = RandomNumberGenerator.GetBytes(32);
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var expires = now.AddDays(lifetimeDays);
        var token = $"racag1.{id:N}.{Base64Url(secret)}";
        var hash = SHA256.HashData(secret);
        CryptographicOperations.ZeroMemory(secret);

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @resource nvarchar(255) = CONCAT('RAC_AGENT_CREDENTIAL:', @agentId); DECLARE @r int; EXEC @r = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51002, 'Agent credential lock unavailable', 1;",
            new object[] { new Microsoft.Data.SqlClient.SqlParameter("@agentId", agentId) }, ct);

        var member = await db.OrganizationMembers.SingleOrDefaultAsync(x => x.Id == agentId, ct);
        if (member is null || member.State is not ("REGISTERED" or "ACTIVE"))
            throw new InvalidOperationException("Agent is not registered or active.");
        if (agentId is "ana" or "rebeca" or "carlos" && member.State != "ACTIVE")
            throw new InvalidOperationException("Leadership credentials require active temporary homologation.");
        if (member.State == "ACTIVE" && agentId is ("ana" or "rebeca" or "carlos"))
        {
            var last = await db.OrganizationLifecycle.AsNoTracking().Where(x => x.MemberId == agentId)
                .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            var lease = RacAgentHomologationStore.ParseExpiry(last);
            if (lease is null || lease <= now)
                throw new InvalidOperationException("Temporary homologation authorization has expired.");
            expires = expires < lease.Value ? expires : lease.Value;
        }

        var previous = await db.AgentCredentials
            .Where(x => x.AgentId == agentId && x.RevokedUtc == null)
            .ToListAsync(ct);
        foreach (var credential in previous)
            credential.RevokedUtc = now;

        db.AgentCredentials.Add(new RacAgentCredential
        {
            Id = id, AgentId = agentId, SecretHash = hash,
            CreatedUtc = now, ExpiresUtc = expires
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new IssuedCredential(id, agentId, token, now, expires);
    }

    public async Task<bool> RevokeAsync(string agentId, Guid credentialId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(agentId) || credentialId == Guid.Empty) return false;
        await using var db = await factory.CreateDbContextAsync(ct);
        var credential = await db.AgentCredentials.SingleOrDefaultAsync(
            x => x.Id == credentialId && x.AgentId == agentId, ct);
        if (credential is null || credential.RevokedUtc is not null) return false;
        credential.RevokedUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<AuthenticatedAgent?> AuthenticateAsync(string? token, CancellationToken ct)
    {
        if (!TryParse(token, out var id, out var secret)) return null;
        try
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            var credential = await db.AgentCredentials.AsNoTracking()
                .Where(x => x.Id == id && x.RevokedUtc == null && x.ExpiresUtc > DateTimeOffset.UtcNow)
                .Join(db.OrganizationMembers.AsNoTracking(),
                    c => c.AgentId, m => m.Id,
                    (c, m) => new { Credential = c, Member = m })
                .SingleOrDefaultAsync(x => x.Member.State == "ACTIVE", ct);
            if (credential is null) return null;
            if (credential.Member.Id is "ana" or "rebeca" or "carlos")
            {
                var latest = await db.OrganizationLifecycle.AsNoTracking()
                    .Where(x => x.MemberId == credential.Member.Id)
                    .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
                var expiry = RacAgentHomologationStore.ParseExpiry(latest);
                if (expiry is null || expiry <= DateTimeOffset.UtcNow) return null;
            }
            var actual = SHA256.HashData(secret);
            try
            {
                if (!CryptographicOperations.FixedTimeEquals(actual, credential.Credential.SecretHash))
                    return null;
            }
            finally { CryptographicOperations.ZeroMemory(actual); }
            return new AuthenticatedAgent(credential.Member.Id, credential.Member.Name, credential.Member.Role, credential.Credential.Id);
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    private static bool TryParse(string? token, out Guid id, out byte[] secret)
    {
        id = Guid.Empty; secret = [];
        // Only the canonical, unpadded token generated by IssueAsync is accepted.
        if (token is null || token.Length != 83) return false;
        var parts = token.Split('.');
        if (parts.Length != 3 || parts[0] != "racag1" || parts[2].Length != 43 ||
            !Guid.TryParseExact(parts[1], "N", out var parsedId) || parsedId == Guid.Empty ||
            !string.Equals(parsedId.ToString("N"), parts[1], StringComparison.Ordinal)) return false;
        id = parsedId;
        try
        {
            var encoded = parts[2].Replace('-', '+').Replace('_', '/');
            encoded = encoded.PadRight(encoded.Length + ((4 - encoded.Length % 4) % 4), '=');
            secret = Convert.FromBase64String(encoded);
            if (secret.Length == 32 && string.Equals(Base64Url(secret), parts[2], StringComparison.Ordinal))
                return true;
        }
        catch (FormatException) { }
        CryptographicOperations.ZeroMemory(secret);
        secret = [];
        id = Guid.Empty;
        return false;
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
