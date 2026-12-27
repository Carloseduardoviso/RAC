using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

/// <summary>Isolated read-only implementation for global active checklist metadata.
/// It does not register itself, grant access, execute jobs or change the queue.</summary>
public sealed class RacLocalChecklistQueueDiagnosticReader(
    IDbContextFactory<RacDbContext> factory, TimeProvider? clock = null) : IRacLocalChecklistQueueDiagnostic
{
    private static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(10);
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private sealed record OwnerProof(Guid OwnerId, Guid SessionId, string Name, string Fingerprint);

    public async Task<RacLocalChecklistQueueDiagnosticSnapshot> ReadAsync(
        ClaimsPrincipal principal, Func<bool> stillPermitted, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var proof = ExactOwner(principal);
        RequireGate(stillPermitted, ct);
        var last = ReadClock();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(ReadBudget);
        var token = budget.Token;

        await using var db = await factory.CreateDbContextAsync(token);
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            db.Database.CurrentTransaction is not null || db.ChangeTracker.Entries().Any())
            throw new InvalidOperationException("Fresh dedicated SQL Server context required.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        RequireGate(stillPermitted, token);
        last = ReadClock(last);
        await RequireOwnerAsync(db, proof, last, token);

        RequireGate(stillPermitted, token);
        // Filter by active status and stop at capacity + 1. Historical rows,
        // identifiers, request/receipt hashes and lease IDs are not projected.
        var rows = await db.Set<RacLocalChecklistJobRecord>().AsNoTracking()
            .Where(x => x.Status == RacTaskStatus.Pending || x.Status == RacTaskStatus.Running)
            .Select(x => new { x.Status, x.UpdatedUtc, x.LeaseUntilUtc })
            .Take(RacLocalChecklistQueue.MaxActiveJobs + 1)
            .ToArrayAsync(token);
        RequireGate(stillPermitted, token);
        var observed = ReadClock(last);
        if (rows.Length > RacLocalChecklistQueue.MaxActiveJobs)
            throw new InvalidOperationException("Checklist diagnostic capacity exceeded.");

        var pending = 0;
        var running = 0;
        var expired = 0;
        foreach (var row in rows)
        {
            if (!CanonicalUtc(row.UpdatedUtc) || row.UpdatedUtc > observed)
                throw new InvalidOperationException("Invalid checklist metadata timestamp.");
            switch (row.Status)
            {
                case RacTaskStatus.Pending when row.LeaseUntilUtc is null:
                    pending++;
                    break;
                case RacTaskStatus.Running when row.LeaseUntilUtc is { } lease &&
                    CanonicalUtc(lease) && lease > row.UpdatedUtc:
                    running++;
                    if (lease <= observed) expired++;
                    break;
                default:
                    throw new InvalidOperationException("Invalid active checklist metadata.");
            }
        }

        // Revalidate the owner proof and session under the same transaction
        // as the bounded metadata observation; no separate cached auth result.
        if (ExactOwner(principal) != proof) throw Denied();
        last = ReadClock(observed);
        var expiry = await RequireOwnerAsync(db, proof, last, token);
        RequireGate(stillPermitted, token);
        last = ReadClock(last);
        if (expiry <= last) throw Denied();
        await tx.CommitAsync(token);
        RequireGate(stillPermitted, token);
        if (ExactOwner(principal) != proof || expiry <= ReadClock(last)) throw Denied();
        return new(pending, running, expired, observed);
    }

    private static async Task<DateTimeOffset> RequireOwnerAsync(
        RacDbContext db, OwnerProof proof, DateTimeOffset now, CancellationToken token)
    {
        var row = await (from session in db.UserSessions.AsNoTracking()
                         join user in db.Users.AsNoTracking() on session.UserId equals user.Id
                         where session.Id == proof.SessionId && user.Id == proof.OwnerId
                         select new { user.Enabled, user.Role, user.UserName, user.PasswordHash, session.ExpiresUtc })
            .SingleOrDefaultAsync(token);
        token.ThrowIfCancellationRequested();
        if (row is null || !row.Enabled || row.Role != RacRoles.Administrator ||
            row.UserName != proof.Name || !CanonicalUtc(row.ExpiresUtc) || row.ExpiresUtc <= now ||
            string.IsNullOrEmpty(row.PasswordHash) ||
            !CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(proof.Fingerprint),
                SHA256.HashData(Encoding.UTF8.GetBytes(row.PasswordHash))))
            throw Denied();
        return row.ExpiresUtc;
    }

    private static OwnerProof ExactOwner(ClaimsPrincipal principal)
    {
        var identities = principal?.Identities.Take(2).ToArray();
        if (identities is not { Length: 1 } || !identities[0].IsAuthenticated ||
            identities[0].AuthenticationType != "RacSession")
            throw Denied();
        var identity = identities[0];
        var name = Single(identity, ClaimTypes.Name);
        var fingerprint = Single(identity, "rac:password-version");
        Span<byte> decoded = stackalloc byte[32];
        if (!CanonicalGuid(Single(identity, ClaimTypes.NameIdentifier), out var owner) ||
            !CanonicalGuid(Single(identity, "rac:session-id"), out var session) ||
            Single(identity, ClaimTypes.Role) != RacRoles.Administrator ||
            name is not { Length: > 0 and <= 256 } || string.IsNullOrWhiteSpace(name) ||
            name != identity.Name || fingerprint is not { Length: 44 } ||
            !Convert.TryFromBase64String(fingerprint, decoded, out var written) ||
            written != decoded.Length || Convert.ToBase64String(decoded) != fingerprint)
            throw Denied();
        return new(owner, session, name, fingerprint);
    }

    private static string? Single(ClaimsIdentity identity, string type)
    {
        var claims = identity.FindAll(type).Take(2).ToArray();
        return claims.Length == 1 ? claims[0].Value : null;
    }

    private static bool CanonicalGuid(string? text, out Guid value) =>
        Guid.TryParseExact(text, "D", out value) && value != Guid.Empty && text == value.ToString("D");

    private static bool CanonicalUtc(DateTimeOffset value) =>
        value != default && value.Offset == TimeSpan.Zero;

    private DateTimeOffset ReadClock(DateTimeOffset? previous = null)
    {
        var now = time.GetUtcNow();
        if (!CanonicalUtc(now) || (previous.HasValue && now < previous.Value))
            throw new InvalidOperationException("Invalid checklist diagnostic clock.");
        return now;
    }

    private static void RequireGate(Func<bool> stillPermitted, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (stillPermitted is null || !stillPermitted())
            throw new InvalidOperationException("Checklist diagnostic unavailable.");
        token.ThrowIfCancellationRequested();
    }

    private static UnauthorizedAccessException Denied() => new("Current owner session required.");
}
