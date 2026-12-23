using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;

namespace RAC.Infrastructure;

/// <summary>Owner-scoped, consultative declarations only. No activation,
/// live model lookup, configuration edit, endpoint from the browser or DI registration.
/// The caller must supply the existing server-authorized local endpoint.
/// Raw pins are internal audit content and are never projected in receipts.</summary>
public sealed class RacLocalModelDraftStore(IDbContextFactory<RacDbContext> factory)
{
    private const int MaximumRevisions=256,MaximumModels=16,MaximumJson=8192;
    private const string Schema="RAC_LOCAL_MODEL_DRAFT_V1";
    private static readonly JsonSerializerOptions Strict=new()
    {
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties=false,
        RespectRequiredConstructorParameters=true,
        MaxDepth=4
    };
    public sealed record DraftModel(string Name,string Digest,string Task,int QualityBasisPoints,
        int LatencyMilliseconds,int ContextTokens,int CapacitySlots)
    {
        public override string ToString()=>"Local model draft (private pin omitted)";
    }
    public sealed record DraftRequest(Guid RequestId,long ExpectedRevision,string Operation,IReadOnlyList<DraftModel> Models);
    public sealed record Receipt(Guid Id,long Revision,string State,DateTimeOffset RecordedUtc)
    {
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }
    public sealed record PublicModel(string Name,string Task,int QualityBasisPoints,int LatencyMilliseconds,
        int ContextTokens,int CapacitySlots);
    public sealed record HistoryItem(Guid Id,long Revision,string State,DateTimeOffset RecordedUtc,
        IReadOnlyList<PublicModel> Models)
    {
        public bool MeasurementsVerified=>false;
        public bool LicenseVerified=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    private static (Guid Id,string Name) Owner(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var identities=principal.Identities.Where(x=>x.IsAuthenticated).ToArray();
        if(identities.Length!=1||identities[0].AuthenticationType!="RacSession")throw Denied();
        var identity=identities[0];
        var ids=identity.FindAll(ClaimTypes.NameIdentifier).ToArray();
        var roles=identity.FindAll(ClaimTypes.Role).ToArray();
        var names=identity.FindAll(ClaimTypes.Name).ToArray();
        if(ids.Length!=1||!Guid.TryParseExact(ids[0].Value,"D",out var id)||id==Guid.Empty||
           roles.Length!=1||roles[0].Value!=RacRoles.Administrator||
           names.Length!=1||string.IsNullOrWhiteSpace(names[0].Value)||identity.Name!=names[0].Value)
            throw Denied();
        return (id,names[0].Value);
    }
    private static UnauthorizedAccessException Denied()=>new("Authenticated RAC owner required.");
    private static ArgumentException Invalid()=>new("Invalid local model draft declaration.");
    public sealed class DraftConflictException():InvalidOperationException("Local model draft revision conflict.");
    private static InvalidOperationException Conflict(bool sessionBound)=>sessionBound
        ?new DraftConflictException():new InvalidOperationException("Local model draft revision conflict.");
    public static bool IsAuthorizedEndpoint(string? endpoint)=>RacLocalOllamaGateway.ValidEndpoint(endpoint);

    private sealed record SessionProof(Guid Id,string PasswordVersion);
    private static SessionProof RequireSession(ClaimsPrincipal principal)
    {
        var identity=principal.Identities.Single(x=>x.IsAuthenticated);
        var sessions=identity.FindAll("rac:session-id").ToArray();
        var versions=identity.FindAll("rac:password-version").ToArray();
        if(sessions.Length!=1||!Guid.TryParseExact(sessions[0].Value,"D",out var id)||id==Guid.Empty||
           sessions[0].Value!=id.ToString("D")||versions.Length!=1||versions[0].Value.Length!=44)
            throw Denied();
        return new(id,versions[0].Value);
    }

    private static void RequirePermit(Func<bool>? stillPermitted)
    {
        if(stillPermitted is not null&&!stillPermitted())throw Unavailable();
    }
    private static InvalidOperationException Unavailable()=>new("Local model draft history unavailable.");
    private static string Digest(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static DraftModel[] Validate(DraftRequest request)
    {
        if(request is null||request.RequestId==Guid.Empty||request.ExpectedRevision is <0 or >=MaximumRevisions||
           request.Operation is not ("CREATE" or "REPLACE" or "ARCHIVE")||request.Models is null||
           request.Models.Count>MaximumModels)throw Invalid();
        var models=request.Models.Take(MaximumModels+1).ToArray();
        if(models.Length!=request.Models.Count||models.Length>MaximumModels||
           (request.Operation=="ARCHIVE"?models.Length!=0:models.Length==0))throw Invalid();
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var model in models)
        {
            if(model is null||!RacLocalOllamaGateway.ValidPin(model.Name,model.Digest)||!names.Add(model.Name)||
               model.Task!="ANA_CHECKLIST"||model.QualityBasisPoints is <0 or >10000||
               model.LatencyMilliseconds is <1 or >120000||model.ContextTokens is <256 or >8192||
               model.CapacitySlots is <0 or >1)throw Invalid();
        }
        return models.OrderBy(x=>x.Name,StringComparer.Ordinal).ToArray();
    }

    private static string RequestHash(Guid owner,Guid request,long expected,string operation,string endpointHash,string json)=>
        Digest(JsonSerializer.Serialize(new{Schema,Owner=owner,Request=request,Expected=expected,Operation=operation,
            EndpointSha256=endpointHash,Snapshot=json}));

    private static bool IsHash(string? value)=>value is {Length:64}&&value.All(x=>x is >= '0' and <= '9' or >= 'A' and <= 'F');

    private static DraftModel[] ReadStored(RacLocalModelDraftRevision row)
    {
        try
        {
            if(row.Id==Guid.Empty||row.OwnerId==Guid.Empty||row.RequestId==Guid.Empty||
               row.Revision is <1 or >MaximumRevisions||row.RecordedUtc.Offset!=TimeSpan.Zero||
               !IsHash(row.RequestSha256)||!IsHash(row.EndpointSha256)||
               row.SnapshotJson is null||row.SnapshotJson.Length>MaximumJson)throw Unavailable();
            var models=JsonSerializer.Deserialize<DraftModel[]>(row.SnapshotJson,Strict);
            var canonical=Validate(new(row.RequestId,row.Revision-1,row.Operation,models!));
            if(JsonSerializer.Serialize(canonical)!=row.SnapshotJson||
               RequestHash(row.OwnerId,row.RequestId,row.Revision-1,row.Operation,row.EndpointSha256,row.SnapshotJson)!=row.RequestSha256)
                throw Unavailable();
            return canonical;
        }
        catch(Exception ex) when(ex is JsonException or ArgumentException){throw Unavailable();}
    }

    private static async Task LockAsync(RacDbContext db,Guid owner,CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @r int; EXEC @r=sp_getapplock @Resource=@resource,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=10000; IF @r<0 THROW 51054,'Local model draft lock unavailable',1;",
            new object[]{new SqlParameter("@resource","RAC_LOCAL_MODEL_DRAFT:"+owner.ToString("N"))},ct);
    }
    private static async Task RevalidateAsync(RacDbContext db,(Guid Id,string Name) owner,SessionProof? session,CancellationToken ct)
    {
        var user=await db.Users.AsNoTracking().Where(x=>x.Id==owner.Id)
            .Select(x=>new{x.Enabled,x.Role,x.UserName,x.PasswordHash}).SingleOrDefaultAsync(ct);
        if(user is null||!user.Enabled||user.Role!=RacRoles.Administrator||user.UserName!=owner.Name)throw Denied();
        if(session is null)return;
        var actual=SHA256.HashData(Encoding.UTF8.GetBytes(user.PasswordHash));
        var supplied=new byte[32];
        if(!Convert.TryFromBase64String(session.PasswordVersion,supplied,out var written)||written!=32||
           Convert.ToBase64String(supplied)!=session.PasswordVersion||
           !CryptographicOperations.FixedTimeEquals(actual,supplied))
            throw Denied();
        var now=DateTimeOffset.UtcNow;
        if(!await db.UserSessions.AsNoTracking().AnyAsync(x=>x.Id==session.Id&&x.UserId==owner.Id&&x.ExpiresUtc>now,ct))
            throw Denied();
    }
    private static Receipt Project(RacLocalModelDraftRevision row)=>new(row.Id,row.Revision,
        row.Operation=="ARCHIVE"?"ARCHIVED":"DRAFT",row.RecordedUtc);

    public Task<Receipt> SaveAsync(ClaimsPrincipal principal,DraftRequest request,string authorizedEndpoint,CancellationToken ct)=>
        SaveCoreAsync(principal,request,authorizedEndpoint,false,null,ct);

    public Task<Receipt> SaveSessionAsync(ClaimsPrincipal principal,DraftRequest request,string authorizedEndpoint,CancellationToken ct,
        Func<bool>? stillPermitted=null)=>SaveCoreAsync(principal,request,authorizedEndpoint,true,stillPermitted,ct);

    private async Task<Receipt> SaveCoreAsync(ClaimsPrincipal principal,DraftRequest request,string authorizedEndpoint,
        bool sessionBound,Func<bool>? stillPermitted,CancellationToken ct)
    {
        var owner=Owner(principal);
        var session=sessionBound?RequireSession(principal):null;
        RequirePermit(stillPermitted);
        var models=Validate(request);
        if(!RacLocalOllamaGateway.ValidEndpoint(authorizedEndpoint))throw Invalid();
        var json=JsonSerializer.Serialize(models);
        if(json.Length>MaximumJson)throw Invalid();
        var endpointHash=Digest(authorizedEndpoint);
        var digest=RequestHash(owner.Id,request.RequestId,request.ExpectedRevision,request.Operation,endpointHash,json);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await LockAsync(db,owner.Id,ct);
        await RevalidateAsync(db,owner,session,ct);
        var rows=db.Set<RacLocalModelDraftRevision>();
        var previous=await rows.AsNoTracking().SingleOrDefaultAsync(x=>x.OwnerId==owner.Id&&x.RequestId==request.RequestId,ct);
        if(previous is not null)
        {
            ReadStored(previous);
            if(previous.RequestSha256!=digest)throw Conflict(sessionBound);
            await RevalidateAsync(db,owner,session,ct);
            RequirePermit(stillPermitted);
            await tx.CommitAsync(ct);
            return Project(previous);
        }
        var head=await rows.AsNoTracking().Where(x=>x.OwnerId==owner.Id).OrderByDescending(x=>x.Revision).FirstOrDefaultAsync(ct);
        if(head is not null)ReadStored(head);
        if((head?.Revision??0)!=request.ExpectedRevision||
           (request.Operation=="CREATE"?head is not null&&head.Operation!="ARCHIVE":head is null||head.Operation=="ARCHIVE"))
            throw Conflict(sessionBound);
        var row=new RacLocalModelDraftRevision
        {
            Id=Guid.NewGuid(),OwnerId=owner.Id,RequestId=request.RequestId,Revision=request.ExpectedRevision+1,
            Operation=request.Operation,RequestSha256=digest,EndpointSha256=endpointHash,SnapshotJson=json,
            RecordedUtc=DateTimeOffset.UtcNow
        };
        RequirePermit(stillPermitted);
        rows.Add(row);
        await db.SaveChangesAsync(ct);
        await RevalidateAsync(db,owner,session,ct);
        RequirePermit(stillPermitted);
        await tx.CommitAsync(ct);
        return Project(row);
    }

    public Task<IReadOnlyList<HistoryItem>> HistoryAsync(ClaimsPrincipal principal,long afterRevision,int limit,CancellationToken ct)=>
        HistoryCoreAsync(principal,afterRevision,limit,false,null,ct);

    public Task<IReadOnlyList<HistoryItem>> HistorySessionAsync(ClaimsPrincipal principal,long afterRevision,int limit,
        CancellationToken ct,Func<bool>? stillPermitted=null)=>HistoryCoreAsync(principal,afterRevision,limit,true,stillPermitted,ct);

    private async Task<IReadOnlyList<HistoryItem>> HistoryCoreAsync(ClaimsPrincipal principal,long afterRevision,int limit,
        bool sessionBound,Func<bool>? stillPermitted,CancellationToken ct)
    {
        var owner=Owner(principal);
        var session=sessionBound?RequireSession(principal):null;
        RequirePermit(stillPermitted);
        if(afterRevision is <0 or >MaximumRevisions||limit is <1 or >100)throw Invalid();
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await LockAsync(db,owner.Id,ct);
        await RevalidateAsync(db,owner,session,ct);
        var rows=await db.Set<RacLocalModelDraftRevision>().AsNoTracking()
            .Where(x=>x.OwnerId==owner.Id&&x.Revision>afterRevision)
            .OrderBy(x=>x.Revision).Take(limit).ToListAsync(ct);
        var result=new List<HistoryItem>();
        foreach(var row in rows)
        {
            if(row.Revision!=afterRevision+result.Count+1)throw Unavailable();
            var models=ReadStored(row);
            var receipt=Project(row);
            result.Add(new(receipt.Id,receipt.Revision,receipt.State,receipt.RecordedUtc,
                models.Select(x=>new PublicModel(x.Name,x.Task,x.QualityBasisPoints,x.LatencyMilliseconds,x.ContextTokens,x.CapacitySlots)).ToArray()));
        }
        await RevalidateAsync(db,owner,session,ct);
        RequirePermit(stillPermitted);
        await tx.CommitAsync(ct);
        return result.AsReadOnly();
    }
}
