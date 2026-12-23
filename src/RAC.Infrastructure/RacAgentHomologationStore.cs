using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;

namespace RAC.Infrastructure;

// A lease is stored in the append-only lifecycle log. Authorization checks enforce its expiry
// even when the application is stopped, and cleanup revokes credentials before restoring state.
public sealed class RacAgentHomologationStore(IDbContextFactory<RacDbContext> factory)
{
    private static readonly IReadOnlyDictionary<string, string> Roles = new Dictionary<string, string>
    {
        ["ana"] = "COORDINATION", ["rebeca"] = "RESEARCH", ["carlos"] = "RISK"
    };
    private const string Started = "HOMOLOGATION_START:";
    private const string Stopped = "HOMOLOGATION_STOP";

    public async Task<DateTimeOffset> StartAsync(string agentId, int minutes, CancellationToken ct)
    {
        if (!Roles.TryGetValue(agentId, out var role)) throw new ArgumentException("Unsupported agent.");
        if (minutes is < 1 or > 15) throw new ArgumentOutOfRangeException(nameof(minutes));
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockAsync(db, agentId, ct);
        var member = await db.OrganizationMembers.SingleOrDefaultAsync(x => x.Id == agentId, ct);
        if (member is null || member.Role != role || member.State != "REGISTERED")
            throw new InvalidOperationException("Agent must be registered with its expected role.");
        var now = DateTimeOffset.UtcNow;
        var expires = now.AddMinutes(minutes);
        // A new lease never inherits previously issued credentials.
        foreach (var credential in await db.AgentCredentials.Where(x => x.AgentId == agentId && x.RevokedUtc == null).ToListAsync(ct))
            credential.RevokedUtc = now;
        member.State = "ACTIVE";
        db.OrganizationLifecycle.Add(new RacOrganizationLifecycle {
            MemberId = agentId, State = "ACTIVE", RecordedUtc = now,
            Reason = Started + expires.UtcDateTime.ToString("O")
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return expires;
    }

    public Task<bool> StopAsync(string agentId,CancellationToken ct) =>
        StopCoreAsync(agentId,expiredOnly:false,ct);

    // A sweep may have observed an expired lease before the administrator
    // stopped and restarted it. Re-check the current lease under the same
    // credential/activation lock, not the stale observation.
    public Task<bool> ExpireIfDueAsync(string agentId,CancellationToken ct) =>
        StopCoreAsync(agentId,expiredOnly:true,ct);

    private async Task<bool> StopCoreAsync(string agentId,bool expiredOnly,CancellationToken ct)
    {
        if (!Roles.ContainsKey(agentId)) return false;
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockAsync(db, agentId, ct);
        var member = await db.OrganizationMembers.SingleOrDefaultAsync(x => x.Id == agentId, ct);
        if (member is null) return false;
        var latest = await db.OrganizationLifecycle.AsNoTracking()
            .Where(x => x.MemberId == agentId).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (member.State != "ACTIVE" || !IsHomologationStart(latest)) return false;
        var now = DateTimeOffset.UtcNow;
        if(expiredOnly)
        {
            var expiry=ParseExpiry(latest);
            if(expiry is null||expiry>now)return false;
        }
        foreach (var credential in await db.AgentCredentials.Where(x => x.AgentId == agentId && x.RevokedUtc == null).ToListAsync(ct))
            credential.RevokedUtc = now;
        member.State = "REGISTERED";
        db.OrganizationLifecycle.Add(new RacOrganizationLifecycle {
            MemberId = agentId, State = "REGISTERED", RecordedUtc = now, Reason = Stopped
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<DateTimeOffset?> ActiveUntilAsync(string agentId, CancellationToken ct)
    {
        if (!Roles.ContainsKey(agentId)) return null;
        await using var db = await factory.CreateDbContextAsync(ct);
        var latest = await db.OrganizationLifecycle.AsNoTracking()
            .Where(x => x.MemberId == agentId).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        return ParseExpiry(latest);
    }

    public async Task<bool> IsActiveAsync(string agentId, CancellationToken ct)
    {
        var expiry = await ActiveUntilAsync(agentId, ct);
        return expiry is not null && expiry > DateTimeOffset.UtcNow;
    }

    public static DateTimeOffset? ParseExpiry(RacOrganizationLifecycle? entry)
    {
        if (!IsHomologationStart(entry)) return null;
        return DateTimeOffset.TryParseExact(entry!.Reason[Started.Length..], "O",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal,
            out var expiry) ? expiry : null;
    }
    private static bool IsHomologationStart(RacOrganizationLifecycle? entry)
        => entry?.State == "ACTIVE" && entry.Reason.StartsWith(Started, StringComparison.Ordinal);

    private static Task LockAsync(RacDbContext db, string agentId, CancellationToken ct)
        => db.Database.ExecuteSqlRawAsync(
            "DECLARE @r int, @resource nvarchar(255) = CONCAT('RAC_AGENT_CREDENTIAL:', @id); EXEC @r = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51002, 'Agent lock unavailable', 1;",
            new object[] { new SqlParameter("@id", agentId) }, ct);
}
