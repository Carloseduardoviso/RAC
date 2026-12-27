using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;

namespace RAC.Infrastructure;

/// <summary>
/// Internal rehearsal of one persisted reporting edge; deliberately not an
/// operational transfer service. Exact disposable LocalDB/fixture entities
/// only, no DI, API, scheduler or production authorization. The two consent
/// records model a TEST contract, not a real independent approval.
/// </summary>
internal sealed class RacOrganizationTransferRehearsalStore(IDbContextFactory<RacDbContext> factory)
{
    private const string DatabasePrefix="RAC_ORG_TRANSFER_REHEARSAL_";
    private const string FixturePrefix="fixture-transfer-";
    private const string AuditPrefix="TRANSFER_REHEARSAL_V1:";
    private static readonly TimeSpan FixtureLeaseLimit=TimeSpan.FromMinutes(2);
    internal sealed record Request(Guid OperationId,string MemberId,string ExpectedSupervisorId,string SupervisorId,string ExpectedPreviewSha256);
    internal sealed record Consent(Guid ActorId,Guid SessionId,Guid OperationId,string PreviewSha256,DateTimeOffset ExpiresUtc,bool Approved);
    internal sealed record Receipt(bool Applied,bool Replayed)
    {
        public bool OperationallyAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    internal async Task<Receipt> ApplyAsync(Request request,Consent owner,Consent risk,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(risk);
        if(request.OperationId==Guid.Empty||!FixtureId(request.MemberId)||!FixtureId(request.ExpectedSupervisorId)||
            !FixtureId(request.SupervisorId)||request.MemberId==request.ExpectedSupervisorId||
            request.MemberId==request.SupervisorId||request.ExpectedSupervisorId==request.SupervisorId||
            !Digest(request.ExpectedPreviewSha256))
            throw new ArgumentException("Invalid bounded fixture transfer request.");
        ct.ThrowIfCancellationRequested();

        await using var db=await factory.CreateDbContextAsync(ct);
        // Reject a nonfixture target BEFORE any connection, schema or SQL call.
        var name=RequireFixtureTarget(db);
        await db.Database.OpenConnectionAsync(ct);
        await using(var command=db.Database.GetDbConnection().CreateCommand())
        {
            command.CommandText="SELECT DB_NAME()";
            if(await command.ExecuteScalarAsync(ct) is not string actual||actual!=name)
                throw new InvalidOperationException("Fixture database identity changed.");
        }
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @r int; EXEC @r=sp_getapplock @Resource='RAC_ORGANIZATION_PROVISIONING', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r<0 THROW 51001, 'Provisioning lock unavailable', 1;",ct);
        await RequireConsentsAsync(db,request,owner,risk,ct);
        var migrations=await db.Database.GetAppliedMigrationsAsync(ct);
        if(!migrations.Contains("20261202004816_OrganizationRegistry",StringComparer.Ordinal)||
            !migrations.Contains("20261222132256_RacUserSessions",StringComparer.Ordinal))
            throw new InvalidOperationException("Fixture registry or sessions unavailable.");

        var ids=new[]{request.MemberId,request.ExpectedSupervisorId,request.SupervisorId};
        var members=await db.OrganizationMembers.Where(x=>ids.Contains(x.Id)).ToListAsync(ct);
        if(members.Count!=3||members.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=3||
            members.Any(x=>!ids.Contains(x.Id,StringComparer.Ordinal)||x.State!="REGISTERED"||x.Essential||
                x.Role!="AUDIT"||x.Asset is not null||x.Version.Length!=8))
            throw new InvalidOperationException("Only inactive non-PAPER fixture members may be rehearsed.");
        if(await db.AgentCredentials.AsNoTracking().AnyAsync(x=>ids.Contains(x.AgentId),ct)||
            await db.OrganizationComputeReservations.AsNoTracking().AnyAsync(x=>ids.Contains(x.MemberId),ct)||
            await db.AgentTasks.AsNoTracking().AnyAsync(x=>ids.Contains(x.Leader)||ids.Contains(x.Specialist),ct))
            throw new InvalidOperationException("Fixture contains credential, reservation or task evidence.");
        var member=members.Single(x=>x.Id==request.MemberId);

        // Existing append-only lifecycle ledger. The operation ID is globally
        // tracked under the same applock. Bind both consents to the request
        // digest without persisting session IDs or mutable approval data.
        var prefix=AuditPrefix+request.OperationId.ToString("N")+":";
        var receiptDigest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_ORG_TRANSFER_REHEARSAL_V1",Database=name,Request=request,
            Owner=owner with {ExpiresUtc=owner.ExpiresUtc.ToUniversalTime()},
            Risk=risk with {ExpiresUtc=risk.ExpiresUtc.ToUniversalTime()}
        })));
        var reason=prefix+receiptDigest;
        var prior=await db.OrganizationLifecycle.AsNoTracking().Where(x=>x.Reason.StartsWith(prefix)).Take(2).ToArrayAsync(ct);
        if(prior.Length>0)
        {
            var last=await db.OrganizationLifecycle.AsNoTracking().Where(x=>x.MemberId==request.MemberId)
                .OrderByDescending(x=>x.Id).Select(x=>x.Id).FirstOrDefaultAsync(ct);
            if(prior.Length!=1||prior[0].MemberId!=request.MemberId||prior[0].Reason!=reason||
                prior[0].State!="REGISTERED"||prior[0].Id!=last||member.ReportsTo!=request.SupervisorId)
                throw new InvalidOperationException("Conflicting or stale fixture operation replay.");
            await RequireConsentsAsync(db,request,owner,risk,ct);
            ct.ThrowIfCancellationRequested();await tx.CommitAsync(ct);
            return new(false,true);
        }

        // No mutation unless the latest full-graph/rowversion and drain digest
        // equals the exact prior owner-reviewed preview in this same transaction.
        var preview=await RacOrganizationTransferReader.ReadWithinTransactionAsync(db,request.MemberId,
            request.ExpectedSupervisorId,request.SupervisorId,ct);
        if(preview.EvidenceSha256!=request.ExpectedPreviewSha256||preview.Status!="STRUCTURAL_PREVIEW_REVIEW_REQUIRED"||
            preview.PendingTasks!=0||preview.OpenPositions!=0||preview.DirectReports!=0||member.ReportsTo!=request.ExpectedSupervisorId)
            throw new InvalidOperationException("Fixture transfer revalidation failed.");
        // EF's existing rowversion concurrency token makes this a CAS.
        // All other fields and histories remain intact.
        member.ReportsTo=request.SupervisorId;
        db.OrganizationLifecycle.Add(new RacOrganizationLifecycle {MemberId=member.Id,State=member.State,
            Reason=reason,RecordedUtc=DateTimeOffset.UtcNow});
        await db.SaveChangesAsync(ct);
        await RequireConsentsAsync(db,request,owner,risk,ct);
        ct.ThrowIfCancellationRequested();await tx.CommitAsync(ct);
        return new(true,false);
    }

    private static async Task RequireConsentsAsync(RacDbContext db,Request request,Consent owner,Consent risk,CancellationToken ct)
    {
        var now=DateTimeOffset.UtcNow;
        if(owner.ActorId==risk.ActorId||owner.SessionId==risk.SessionId||
            !ValidConsent(request,owner,now)||!ValidConsent(request,risk,now))
            throw new UnauthorizedAccessException("Distinct current fixture consents required.");
        foreach(var pair in new[]{(Consent:owner,Role:RacRoles.Administrator),(Consent:risk,Role:RacRoles.RiskReviewer)})
        {
            var actor=await db.Users.AsNoTracking().Where(x=>x.Id==pair.Consent.ActorId)
                .Select(x=>new{x.Enabled,x.Role}).SingleOrDefaultAsync(ct);
            if(actor is null||!actor.Enabled||actor.Role!=pair.Role||
                !await db.UserSessions.AsNoTracking().AnyAsync(x=>x.Id==pair.Consent.SessionId&&
                    x.UserId==pair.Consent.ActorId&&x.ExpiresUtc>now,ct))
                throw new UnauthorizedAccessException("Current fixture session required.");
        }
        if(owner.ExpiresUtc<=DateTimeOffset.UtcNow||risk.ExpiresUtc<=DateTimeOffset.UtcNow)
            throw new UnauthorizedAccessException("Fixture consent expired.");
    }

    private static bool ValidConsent(Request request,Consent consent,DateTimeOffset now)=>
        consent.Approved&&consent.ActorId!=Guid.Empty&&consent.SessionId!=Guid.Empty&&consent.OperationId==request.OperationId&&
        consent.PreviewSha256==request.ExpectedPreviewSha256&&consent.ExpiresUtc>now&&consent.ExpiresUtc-now<=FixtureLeaseLimit;

    private static string RequireFixtureTarget(RacDbContext db)
    {
        if(db.Database.ProviderName!="Microsoft.EntityFrameworkCore.SqlServer"||
            db.Database.GetDbConnection() is not SqlConnection connection||connection.State!=ConnectionState.Closed)
            throw new InvalidOperationException("An unopened isolated SQL fixture is required.");
        var cs=new SqlConnectionStringBuilder(connection.ConnectionString);
        var name=cs.InitialCatalog;
        if(!string.Equals(cs.DataSource,@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase)||
            !cs.IntegratedSecurity||cs.Pooling||!string.IsNullOrEmpty(cs.AttachDBFilename)||
            !string.IsNullOrEmpty(cs.FailoverPartner)||!string.IsNullOrEmpty(cs.UserID)||!string.IsNullOrEmpty(cs.Password)||
            !name.StartsWith(DatabasePrefix,StringComparison.Ordinal)||
            !Guid.TryParseExact(name[DatabasePrefix.Length..],"N",out var id)||id==Guid.Empty||
            name!=DatabasePrefix+id.ToString("N"))
            throw new InvalidOperationException("Non-rehearsal database denied before connection.");
        return name;
    }

    private static bool FixtureId(string? id)=>id is {Length:>17 and <=80}&&id.StartsWith(FixturePrefix,StringComparison.Ordinal)&&
        id.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    private static bool Digest(string? value)=>value is {Length:64}&&value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
}
