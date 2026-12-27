using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

/// <summary>
/// Internal synthetic lifecycle rehearsal only. Not registered with DI, exposed
/// by HTTP, or used by workers. Its history and competency declarations are
/// fixture evidence, not certification, approval of real lifecycle changes,
/// or proof of actual memory continuity.
/// </summary>
internal sealed class RacOrganizationLifecycleRehearsalStore(IDbContextFactory<RacDbContext> factory)
{
    private const string DatabasePrefix="RAC_LIFECYCLE_REHEARSAL_";
    private const string FixturePrefix="fixture-life-";
    private const string AuditPrefix="LIFECYCLE_REHEARSAL_V1:";
    private const string Baseline="FIXTURE_LIFECYCLE_BASELINE";
    private const int MaxHistory=128;

    internal sealed record Preview(bool Eligible,string State,string TargetState,string Reason,
        string EvidenceSha256,string HistoryContinuitySha256)
    {
        public bool OperationallyAuthorized=>false;
        public bool TradingAuthorized=>false;
        public bool TrainingVerified=>false;
        public bool ActualMemoryContinuityVerified=>false;
    }

    internal sealed record Receipt(bool Applied,bool Replayed)
    {
        public bool OperationallyAuthorized=>false;
        public bool TradingAuthorized=>false;
        public bool ActivationAuthorized=>false;
        public bool TrainingVerified=>false;
    }

    internal async Task<Preview> InspectAsync(string memberId,string targetState,
        RacOrganizationTrainingPolicy.Observation[]? observations,string? continuity,CancellationToken ct)
    {
        ValidateInputs(memberId,targetState,observations,continuity);
        var input=observations?.ToArray();
        await using var db=await factory.CreateDbContextAsync(ct);
        var name=await OpenFixtureAsync(db,ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var (_,_,preview)=await ReadAsync(db,name,memberId,targetState,input,continuity,ct);
        await tx.CommitAsync(ct);
        return preview;
    }

    internal async Task<Receipt> ApplyAsync(Guid operationId,string memberId,string targetState,string previewDigest,
        RacOrganizationTransferRehearsalStore.Consent owner,RacOrganizationTransferRehearsalStore.Consent risk,
        RacOrganizationTrainingPolicy.Observation[]? observations,string? continuity,CancellationToken ct)
    {
        ValidateInputs(memberId,targetState,observations,continuity);
        if(operationId==Guid.Empty||!Digest(previewDigest))
            throw new ArgumentException("Invalid bounded fixture operation.");
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(risk);
        var input=observations?.ToArray();
        ct.ThrowIfCancellationRequested();

        await using var db=await factory.CreateDbContextAsync(ct);
        var name=await OpenFixtureAsync(db,ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @r int; EXEC @r=sp_getapplock @Resource='RAC_ORGANIZATION_PROVISIONING', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r<0 THROW 51001,'Provisioning lock unavailable',1;",ct);
        await RequireConsentsAsync(db,operationId,previewDigest,owner,risk,ct);

        var (member,history,preview)=await ReadAsync(db,name,memberId,targetState,input,continuity,ct);
        var prefix=AuditPrefix+operationId.ToString("N")+":";
        var receiptDigest=Hash(new{Schema="RAC_LIFECYCLE_REHEARSAL_RECEIPT_V1",Database=name,operationId,
            memberId,targetState,previewDigest,Observations=input,Continuity=continuity,
            Owner=owner with {ExpiresUtc=owner.ExpiresUtc.ToUniversalTime()},
            Risk=risk with {ExpiresUtc=risk.ExpiresUtc.ToUniversalTime()}});
        var prior=await db.OrganizationLifecycle.AsNoTracking().Where(x=>x.Reason.StartsWith(prefix)).Take(2).ToArrayAsync(ct);
        if(prior.Length>0)
        {
            // Exact replay is a no-op only when the original receipt is still
            // the latest member history and the current rowversion is the one
            // actually returned by the original committed change.
            if(prior.Length!=1||prior[0].Id!=history[^1].Id||prior[0].MemberId!=memberId||
                !TryAudit(prior[0],out var recordedOp,out _,out var destination,out var recordedDigest,out var recordedVersion)||
                recordedOp!=operationId||destination!=targetState||recordedDigest!=receiptDigest||
                recordedVersion!=Convert.ToHexString(member.Version)||member.State!=targetState)
                throw new InvalidOperationException("Conflicting or stale lifecycle rehearsal replay.");
            await RequireConsentsAsync(db,operationId,previewDigest,owner,risk,ct);
            await tx.CommitAsync(ct);
            return new(false,true);
        }

        if(!preview.Eligible||preview.EvidenceSha256!=previewDigest||history.Length>=MaxHistory)
            throw new InvalidOperationException("Lifecycle fixture preview changed or denied.");
        // Existing EF rowversion is the CAS. First save obtains the committed
        // candidate post-version; neither this save nor the audit becomes
        // durable until the same transaction commits.
        string previous=member.State;
        member.State=targetState;
        await db.SaveChangesAsync(ct);
        if(member.Version.Length!=8)throw new InvalidOperationException("Fixture rowversion unavailable.");
        var recorded=DateTimeOffset.UtcNow;
        if(recorded<history[^1].RecordedUtc)throw new InvalidOperationException("Fixture clock regressed.");
        db.OrganizationLifecycle.Add(new RacOrganizationLifecycle {MemberId=memberId,State=targetState,
            Reason=prefix+previous+":"+targetState+":"+receiptDigest+":"+Convert.ToHexString(member.Version),RecordedUtc=recorded});
        await db.SaveChangesAsync(ct);
        await RequireConsentsAsync(db,operationId,previewDigest,owner,risk,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return new(true,false);
    }

    private static async Task<(RacOrganizationMember Member,RacOrganizationLifecycle[] History,Preview Preview)> ReadAsync(
        RacDbContext db,string name,string memberId,string targetState,RacOrganizationTrainingPolicy.Observation[]? observations,
        string? continuity,CancellationToken ct)
    {
        var member=await db.OrganizationMembers.SingleOrDefaultAsync(x=>x.Id==memberId,ct);
        if(member is null||member.Id!=memberId||member.Role!="AUDIT"||member.Asset is not null||
            member.Version.Length!=8||member.CreatedUtc==default)
            throw new InvalidOperationException("Unknown or non-fixture member.");
        if(await db.AgentCredentials.AsNoTracking().AnyAsync(x=>x.AgentId==memberId,ct)||
            await db.OrganizationComputeReservations.AsNoTracking().AnyAsync(x=>x.MemberId==memberId,ct))
            throw new InvalidOperationException("Rehearsal member contains credentials or reservation.");
        var history=await db.OrganizationLifecycle.AsNoTracking().Where(x=>x.MemberId==memberId)
            .OrderBy(x=>x.Id).Take(MaxHistory+1).ToArrayAsync(ct);
        var now=DateTimeOffset.UtcNow;
        if(history.Length is 0 or >MaxHistory||history.Any(x=>x.MemberId!=memberId||x.RecordedUtc<member.CreatedUtc||x.RecordedUtc>now)||
            history[0].State!="REGISTERED"||history[0].Reason!=Baseline||history[0].RecordedUtc!=member.CreatedUtc)
            throw new InvalidOperationException("Fixture history missing or inconsistent.");
        var operations=new HashSet<Guid>();
        string state=history[0].State;
        string? postVersion=null;
        for(int i=1;i<history.Length;i++)
        {
            if(!TryAudit(history[i],out var operation,out var from,out var to,out _,out postVersion)||
                !operations.Add(operation)||from!=state||!Allowed(from,to)||to!=history[i].State||
                history[i].RecordedUtc<history[i-1].RecordedUtc)
                throw new InvalidOperationException("Invalid append-only fixture history.");
            state=to;
        }
        if(member.State!=state||(postVersion is not null&&postVersion!=Convert.ToHexString(member.Version)))
            throw new InvalidOperationException("Current fixture state or version differs from history.");

        var drain=await RacOrganizationDrainReader.ReadWithinTransactionAsync(db,memberId,ct);
        var historyDigest=Hash(new {Schema="RAC_LIFECYCLE_REHEARSAL_HISTORY_V1",Database=name,memberId,member.Role,
            Rows=history.Select(x=>new{x.Id,x.MemberId,x.State,x.Reason,RecordedUtc=x.RecordedUtc.ToUniversalTime()})});
        var reason="FIXTURE_TRANSITION_REVIEW";
        bool eligible=true;
        if(member.Essential||RacOrganization.Leaders.Any(x=>x.Id==memberId))
        {reason="ESSENTIAL_REVIEW_REQUIRED";eligible=false;}
        else if((state,targetState) is not ("DEACTIVATED","REGISTERED")&&((observations?.Length??0)!=0||continuity is not null))
        {reason="UNEXPECTED_TRANSITION_EVIDENCE";eligible=false;}
        else if(!Allowed(state,targetState))
        {reason="INVALID_FIXTURE_TRANSITION";eligible=false;}
        else if(targetState=="DEACTIVATED"||(state=="DEACTIVATED"&&targetState=="REGISTERED"))
        {
            // The same SQL drain contract covers corrupt/unknown task status,
            // open positions, essential members and direct reports.
            if(!drain.Decision.EligibleForReview||drain.PendingTasks!=0||drain.OpenPositions!=0||drain.DirectReports!=0)
            {reason=drain.Decision.State;eligible=false;}
            else if(state=="DEACTIVATED")
            {
                var plan=RacOrganizationTrainingPolicy.Create(memberId,member.Role);
                var assessment=RacOrganizationTrainingPolicy.Assess(plan,observations??[],now);
                // Shape and completeness of explicitly synthetic evidence only.
                // Do not claim independent competency or actual memory access.
                if(assessment.Status!="INDEPENDENT_REVIEW_REQUIRED"||observations is null||
                    observations.Any(x=>x.ObservedUtc<history[^1].RecordedUtc)||
                    continuity!=historyDigest)
                {reason="SYNTHETIC_COMPETENCY_OR_HISTORY_REQUIRED";eligible=false;}
            }
        }
        var digest=Hash(new {Schema="RAC_LIFECYCLE_REHEARSAL_PREVIEW_V1",Database=name,memberId,targetState,
            member.Name,member.Role,member.Asset,member.ReportsTo,member.State,member.Essential,member.Version,
            member.CreatedUtc,drain.PendingTasks,drain.OpenPositions,drain.DirectReports,History=historyDigest,
            Observations=observations,Continuity=continuity,eligible,reason});
        return (member,history,new(eligible,state,targetState,reason,digest,historyDigest));
    }

    private static bool Allowed(string from,string to)=>(from,to) is
        ("REGISTERED","DRAINING") or ("DRAINING","DEACTIVATED") or ("DRAINING","REGISTERED") or ("DEACTIVATED","REGISTERED");

    private static bool TryAudit(RacOrganizationLifecycle row,out Guid operation,out string from,out string to,out string digest,out string postVersion)
    {
        operation=Guid.Empty;from=to=digest=postVersion="";
        if(!row.Reason.StartsWith(AuditPrefix,StringComparison.Ordinal))return false;
        var parts=row.Reason[AuditPrefix.Length..].Split(':');
        if(parts.Length!=5||!Guid.TryParseExact(parts[0],"N",out operation)||operation==Guid.Empty||
            parts[0]!=operation.ToString("N")||!Digest(parts[3])||!Hex(parts[4],16))return false;
        from=parts[1];to=parts[2];digest=parts[3];postVersion=parts[4];
        return true;
    }
    private static async Task RequireConsentsAsync(RacDbContext db,Guid operationId,string previewDigest,
        RacOrganizationTransferRehearsalStore.Consent owner,RacOrganizationTransferRehearsalStore.Consent risk,CancellationToken ct)
    {
        var now=DateTimeOffset.UtcNow;
        bool Valid(RacOrganizationTransferRehearsalStore.Consent c)=>c.Approved&&c.ActorId!=Guid.Empty&&
            c.SessionId!=Guid.Empty&&c.OperationId==operationId&&c.PreviewSha256==previewDigest&&
            c.ExpiresUtc>now&&c.ExpiresUtc-now<=TimeSpan.FromMinutes(2);
        if(owner.ActorId==risk.ActorId||owner.SessionId==risk.SessionId||!Valid(owner)||!Valid(risk))
            throw new UnauthorizedAccessException("Distinct current owner and risk fixture approvals required.");
        foreach(var pair in new[]{(Consent:owner,Role:RacRoles.Administrator,Name:"fixture-owner"),
            (Consent:risk,Role:RacRoles.RiskReviewer,Name:"fixture-risk")})
        {
            var actor=await db.Users.AsNoTracking().Where(x=>x.Id==pair.Consent.ActorId)
                .Select(x=>new{x.Enabled,x.Role,x.UserName,x.NormalizedUserName}).SingleOrDefaultAsync(ct);
            if(actor is null||!actor.Enabled||actor.Role!=pair.Role||actor.UserName!=pair.Name||
                actor.NormalizedUserName!=pair.Name.ToUpperInvariant()||
                !await db.UserSessions.AsNoTracking().AnyAsync(x=>x.Id==pair.Consent.SessionId&&x.UserId==pair.Consent.ActorId&&x.ExpiresUtc>now,ct))
                throw new UnauthorizedAccessException("Current fixture session required.");
        }
        if(owner.ExpiresUtc<=DateTimeOffset.UtcNow||risk.ExpiresUtc<=DateTimeOffset.UtcNow)
            throw new UnauthorizedAccessException("Fixture consent expired.");
    }
    private static async Task<string> OpenFixtureAsync(RacDbContext db,CancellationToken ct)
    {
        // Refuse every nonfixture configured target before opening a connection.
        if(db.Database.ProviderName!="Microsoft.EntityFrameworkCore.SqlServer"||
            db.Database.GetDbConnection() is not SqlConnection connection||connection.State!=ConnectionState.Closed)
            throw new InvalidOperationException("Non-rehearsal database denied before connection.");
        var cs=new SqlConnectionStringBuilder(connection.ConnectionString);
        var name=cs.InitialCatalog;
        if(!string.Equals(cs.DataSource,@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase)||
            !cs.IntegratedSecurity||cs.Pooling||!string.IsNullOrEmpty(cs.AttachDBFilename)||
            !string.IsNullOrEmpty(cs.FailoverPartner)||!string.IsNullOrEmpty(cs.UserID)||!string.IsNullOrEmpty(cs.Password)||
            !name.StartsWith(DatabasePrefix,StringComparison.Ordinal)||
            !Guid.TryParseExact(name[DatabasePrefix.Length..],"N",out var id)||id==Guid.Empty||
            name!=DatabasePrefix+id.ToString("N"))
            throw new InvalidOperationException("Non-rehearsal database denied before connection.");
        await db.Database.OpenConnectionAsync(ct);
        await using var command=connection.CreateCommand();
        command.CommandText="SELECT DB_NAME()";
        if(await command.ExecuteScalarAsync(ct) is not string actual||actual!=name)
            throw new InvalidOperationException("Fixture database identity changed.");
        return name;
    }
    private static void ValidateInputs(string memberId,string targetState,RacOrganizationTrainingPolicy.Observation[]? observations,string? continuity)
    {
        if(memberId is not {Length:>13 and <=80}||!memberId.StartsWith(FixturePrefix,StringComparison.Ordinal)||
            !memberId.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')||
            targetState is not ("REGISTERED" or "DRAINING" or "DEACTIVATED")||observations is {Length:>32}||
            (observations is not null&&observations.Any(x=>x is null||x.ModuleId is not {Length:>0 and <=80}||
                x.PlanId is not {Length:64}||x.EvidenceSha256 is not {Length:64}))||
            (continuity is not null&&!Digest(continuity)))
            throw new ArgumentException("Invalid bounded lifecycle fixture input.");
    }
    private static bool Hex(string? value,int length)=>value is not null&&value.Length==length&&value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
    private static bool Digest(string? value)=>Hex(value,64);
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
