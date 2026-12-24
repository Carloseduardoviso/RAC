using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;

namespace RAC.Infrastructure;

/// <summary>Internal inert metadata declaration audit. Caller authentication is
/// required; the session-bound principal is revalidated within each transaction.
/// A local review receipt is not source rights, effective ACL, or verified independent identity.
/// No operational DI, source content, embeddings or retrieval.</summary>
internal sealed class RacKnowledgeAuthorizationReceiptStore(IDbContextFactory<RacDbContext> factory,TimeProvider time)
{
    private const string Awaiting="DECLARED_AWAITING_REVIEW";
    private const string Recorded="DECLARED_REVIEW_RECORDED";
    private const string Rejected="DECLARED_REVIEW_REJECTED";
    internal sealed record Declaration(Guid MemoryId,Guid ReviewerUserId,string RightsEvidenceSha256,string CustodyEvidenceSha256,DateTimeOffset ExpiresUtc)
    {
        public override string ToString()=>"Inert knowledge declaration (private binding omitted)";
    }
    internal sealed record Review(Guid DeclarationId,Guid MemoryId,string RightsEvidenceSha256,string CustodyEvidenceSha256,bool Approved)
    {
        public override string ToString()=>"Local knowledge review (private binding omitted)";
    }
    internal sealed record Receipt(Guid Id,string Status)
    {
        public bool ScopeVerified=>false;
        public bool LicenseVerified=>false;
        public bool ReviewerIdentityVerified=>false;
        public bool CanPersistEmbedding=>false;
        public bool CanRetrieve=>false;
        public bool TradingAuthorized=>false;
    }
    private sealed record Actor(Guid Id,Guid SessionId,string Name,string Role,string PasswordVersion);
    private sealed record History(RacKnowledgeAclReceiptEvent? Review,RacKnowledgeAclReceiptEvent? Revoke);

    private DateTimeOffset Now()=>time.GetUtcNow().ToUniversalTime();
    private static UnauthorizedAccessException Denied()=>new("Authorized active RAC session and exact declaration scope required.");
    private static readonly object ConflictMarker=new();
    private static InvalidOperationException Conflict()
    {
        var error=new InvalidOperationException("Knowledge declaration is invalid, unavailable, stale or conflicting.");
        error.Data[ConflictMarker]=ConflictMarker;
        return error;
    }
    internal static bool IsConflict(InvalidOperationException error)=>ReferenceEquals(error.Data[ConflictMarker],ConflictMarker);
    private static void RequirePermit(Func<bool>? permit)
    {
        if(permit is not null&&!permit())throw new InvalidOperationException("Knowledge receipt transport unavailable.");
    }
    private static bool Hash(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');

    private static Actor RequirePrincipal(ClaimsPrincipal principal,string role)
    {
        if(principal is null)throw Denied();
        var identities=principal.Identities.ToArray();
        if(identities.Length!=1||!identities[0].IsAuthenticated||identities[0].AuthenticationType!="RacSession")throw Denied();
        var identity=identities[0];
        string Claim(string type)
        {
            var values=identity.FindAll(type).Select(c=>c.Value).ToArray();
            if(values.Length!=1)throw Denied();
            return values[0];
        }
        static Guid Id(string value)
        {
            if(!Guid.TryParseExact(value,"D",out var id)||id==Guid.Empty||value!=id.ToString("D"))throw Denied();
            return id;
        }
        var id=Id(Claim(ClaimTypes.NameIdentifier));var session=Id(Claim("rac:session-id"));
        var name=Claim(ClaimTypes.Name);var version=Claim("rac:password-version");
        if(Claim(ClaimTypes.Role)!=role||identity.Name!=name||string.IsNullOrWhiteSpace(name)||version.Length!=44)
            throw Denied();
        return new(id,session,name,role,version);
    }

    private static bool PasswordVersionMatches(string version,string passwordHash)
    {
        Span<byte> supplied=stackalloc byte[32];
        if(!Convert.TryFromBase64String(version,supplied,out var written)||written!=supplied.Length||
            Convert.ToBase64String(supplied)!=version)return false;
        var expected=SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash));
        try{return CryptographicOperations.FixedTimeEquals(supplied,expected);}
        finally{CryptographicOperations.ZeroMemory(supplied);CryptographicOperations.ZeroMemory(expected);}
    }

    private static async Task RequireActiveAsync(RacDbContext db,Actor actor,DateTimeOffset now,CancellationToken ct)
    {
        var user=await db.Users.AsNoTracking().Where(x=>x.Id==actor.Id)
            .Select(x=>new{x.Enabled,x.Role,x.UserName,x.PasswordHash}).SingleOrDefaultAsync(ct);
        if(user is null||!user.Enabled||user.Role!=actor.Role||user.UserName!=actor.Name||
            !PasswordVersionMatches(actor.PasswordVersion,user.PasswordHash)||
            !await db.UserSessions.AsNoTracking().AnyAsync(x=>x.Id==actor.SessionId&&x.UserId==actor.Id&&x.ExpiresUtc>now,ct))
            throw Denied();
    }

    // Session identifiers, not password-version claims, are retained in the
    // inert audit rows. Prior submitter linkage is not an authorization proof.
    private static async Task<bool> ActiveAccountAsync(RacDbContext db,Guid id,string role,CancellationToken ct)
        =>await db.Users.AsNoTracking().AnyAsync(x=>x.Id==id&&x.Enabled&&x.Role==role,ct);
    private static async Task<bool> ActiveRecordedSessionAsync(RacDbContext db,Guid id,Guid session,string role,DateTimeOffset now,CancellationToken ct)
        =>await ActiveAccountAsync(db,id,role,ct)&&await db.UserSessions.AsNoTracking()
            .AnyAsync(x=>x.Id==session&&x.UserId==id&&x.ExpiresUtc>now,ct);

    private static async Task LockAsync(RacDbContext db,string resource,CancellationToken ct)
    {
        // The resource is derived from canonical GUIDs only and is parameterized.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""DECLARE @r int; EXEC @r=sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r<0 THROW 51057,'Knowledge declaration lock unavailable',1;""",ct);
    }

    private static async Task<string?> SourceFingerprintAsync(RacDbContext db,Guid memoryId,DateTimeOffset now,CancellationToken ct)
    {
        var memory=await db.CollectiveMemory.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==memoryId,ct);
        var origin=await RacCollectiveMemoryProvenanceReader.ReadWithinTransactionAsync(db,memory,ct);
        if(origin is null||origin.MemoryId!=memoryId||origin.SourceType!="KNOWLEDGE"||
            origin.PublicationDoi is not {Length:>0 and <=255}||origin.SourceUtc==default||origin.RegisteredUtc==default||
            origin.SourceUtc>origin.RegisteredUtc||origin.RegisteredUtc>now)return null;
        // This is only a version fingerprint of metadata; a metadata match
        // does not prove unchanged document/abstract content or rights.
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_KNOWLEDGE_METADATA_BINDING_V1",origin.MemoryId,origin.SourceType,
            origin.SourceId,origin.SourceUtc,origin.RegisteredBy,origin.RegisteredUtc,origin.PublicationDoi
        })));
    }

    private static void ValidateStored(RacKnowledgeAclDeclaration d)
    {
        if(d.Id==Guid.Empty||d.MemoryId==Guid.Empty||d.OwnerId==Guid.Empty||d.OwnerSessionId==Guid.Empty||
            d.ReviewerId==Guid.Empty||d.OwnerId==d.ReviewerId||!Hash(d.SourceMetadataSha256)||
            !Hash(d.RightsEvidenceSha256)||!Hash(d.CustodyEvidenceSha256)||
            d.IssuedUtc.Offset!=TimeSpan.Zero||d.ExpiresUtc.Offset!=TimeSpan.Zero||
            d.ExpiresUtc<=d.IssuedUtc||d.ExpiresUtc-d.IssuedUtc>TimeSpan.FromMinutes(15))
            throw Conflict();
    }

    private static async Task<RacKnowledgeAclDeclaration> BoundAsync(RacDbContext db,Guid id,Guid memoryId,Guid actor,
        bool reviewer,CancellationToken ct)
    {
        if(id==Guid.Empty||memoryId==Guid.Empty)throw new ArgumentException("Invalid declaration identity.");
        var query=db.Set<RacKnowledgeAclDeclaration>().AsNoTracking().Where(x=>x.Id==id&&x.MemoryId==memoryId);
        var row=await (reviewer?query.Where(x=>x.ReviewerId==actor):query.Where(x=>x.OwnerId==actor)).SingleOrDefaultAsync(ct);
        if(row is null)throw Denied();
        ValidateStored(row);
        return row;
    }

    private static async Task<History> HistoryAsync(RacDbContext db,RacKnowledgeAclDeclaration row,DateTimeOffset now,CancellationToken ct)
    {
        var events=await db.Set<RacKnowledgeAclReceiptEvent>().AsNoTracking()
            .Where(x=>x.DeclarationId==row.Id).Take(3).ToArrayAsync(ct);
        RacKnowledgeAclReceiptEvent? review=null,revoke=null;
        foreach(var evt in events)
        {
            if(evt.Id==Guid.Empty||evt.DeclarationId!=row.Id||evt.ActorSessionId==Guid.Empty||
                evt.RecordedUtc.Offset!=TimeSpan.Zero||evt.RecordedUtc<row.IssuedUtc||evt.RecordedUtc>now)throw Conflict();
            if(evt.Operation=="REVIEW"&&evt.ActorId==row.ReviewerId&&evt.Approved.HasValue&&review is null&&evt.RecordedUtc<row.ExpiresUtc)
                review=evt;
            else if(evt.Operation=="REVOKE"&&evt.ActorId==row.OwnerId&&evt.Approved is null&&revoke is null)
                revoke=evt;
            else throw Conflict();
        }
        if(review is not null&&revoke is not null&&review.RecordedUtc>revoke.RecordedUtc)throw Conflict();
        return new(review,revoke);
    }

    private static RacKnowledgeAclReceiptEvent Event(RacKnowledgeAclDeclaration row,Actor actor,string operation,bool? approved,DateTimeOffset now)
        =>new(){Id=Guid.NewGuid(),DeclarationId=row.Id,ActorId=actor.Id,ActorSessionId=actor.SessionId,
            Operation=operation,Approved=approved,RecordedUtc=now};

    internal async Task<Receipt> CreateAsync(ClaimsPrincipal principal,Declaration declaration,CancellationToken ct,Func<bool>? permit=null)
    {
        ct.ThrowIfCancellationRequested();
        RequirePermit(permit);
        var actor=RequirePrincipal(principal,RacRoles.Administrator);
        var now=Now();
        if(declaration is null||declaration.MemoryId==Guid.Empty||declaration.ReviewerUserId==Guid.Empty||
            !Hash(declaration.RightsEvidenceSha256)||!Hash(declaration.CustodyEvidenceSha256)||
            declaration.ExpiresUtc.Offset!=TimeSpan.Zero||declaration.ExpiresUtc<=now||
            declaration.ExpiresUtc-now>TimeSpan.FromMinutes(15))throw new ArgumentException("Invalid knowledge declaration.");
        if(declaration.ReviewerUserId==actor.Id)throw Denied();
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await LockAsync(db,"RAC_KNOWLEDGE_DECLARE:"+actor.Id.ToString("N")+":"+declaration.MemoryId.ToString("N"),ct);
        await RequireActiveAsync(db,actor,Now(),ct);
        if(!await ActiveAccountAsync(db,declaration.ReviewerUserId,RacRoles.RiskReviewer,ct))throw Denied();
        if(await db.Set<RacKnowledgeAclDeclaration>().AnyAsync(x=>x.OwnerId==actor.Id&&x.MemoryId==declaration.MemoryId,ct))
            throw Conflict();
        var fingerprint=await SourceFingerprintAsync(db,declaration.MemoryId,Now(),ct)??throw Conflict();
        now=Now();
        if(declaration.ExpiresUtc<=now||declaration.ExpiresUtc-now>TimeSpan.FromMinutes(15))throw Conflict();
        var row=new RacKnowledgeAclDeclaration{Id=Guid.NewGuid(),OwnerId=actor.Id,OwnerSessionId=actor.SessionId,
            MemoryId=declaration.MemoryId,ReviewerId=declaration.ReviewerUserId,SourceMetadataSha256=fingerprint,
            RightsEvidenceSha256=declaration.RightsEvidenceSha256,CustodyEvidenceSha256=declaration.CustodyEvidenceSha256,
            IssuedUtc=now,ExpiresUtc=declaration.ExpiresUtc};
        db.Set<RacKnowledgeAclDeclaration>().Add(row);
        await db.SaveChangesAsync(ct);
        await RequireActiveAsync(db,actor,Now(),ct);
        if(!await ActiveAccountAsync(db,row.ReviewerId,RacRoles.RiskReviewer,ct)||Now()>=row.ExpiresUtc)throw Conflict();
        ct.ThrowIfCancellationRequested();RequirePermit(permit);await tx.CommitAsync(ct);
        return new(row.Id,Awaiting);
    }

    internal async Task<Receipt> ReviewAsync(ClaimsPrincipal principal,Review review,CancellationToken ct,Func<bool>? permit=null)
    {
        ct.ThrowIfCancellationRequested();
        RequirePermit(permit);
        var actor=RequirePrincipal(principal,RacRoles.RiskReviewer);
        if(review is null||!Hash(review.RightsEvidenceSha256)||!Hash(review.CustodyEvidenceSha256))
            throw new ArgumentException("Invalid knowledge review declaration.");
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await LockAsync(db,"RAC_KNOWLEDGE_RECEIPT:"+review.DeclarationId.ToString("N"),ct);
        await RequireActiveAsync(db,actor,Now(),ct);
        var row=await BoundAsync(db,review.DeclarationId,review.MemoryId,actor.Id,true,ct);
        var now=Now();var history=await HistoryAsync(db,row,now,ct);
        if(row.OwnerId==actor.Id||row.IssuedUtc>now||row.ExpiresUtc<=now||history.Review is not null||history.Revoke is not null||
            row.RightsEvidenceSha256!=review.RightsEvidenceSha256||row.CustodyEvidenceSha256!=review.CustodyEvidenceSha256||
            !await ActiveRecordedSessionAsync(db,row.OwnerId,row.OwnerSessionId,RacRoles.Administrator,now,ct)||
            await SourceFingerprintAsync(db,row.MemoryId,now,ct)!=row.SourceMetadataSha256)throw Conflict();
        db.Set<RacKnowledgeAclReceiptEvent>().Add(Event(row,actor,"REVIEW",review.Approved,now));
        await db.SaveChangesAsync(ct);
        await RequireActiveAsync(db,actor,Now(),ct);
        if(!await ActiveRecordedSessionAsync(db,row.OwnerId,row.OwnerSessionId,RacRoles.Administrator,Now(),ct)||Now()>=row.ExpiresUtc)
            throw Conflict();
        ct.ThrowIfCancellationRequested();RequirePermit(permit);await tx.CommitAsync(ct);
        return new(row.Id,review.Approved?Recorded:Rejected);
    }

    internal async Task<Receipt> InspectAsync(ClaimsPrincipal principal,Guid id,Guid memoryId,CancellationToken ct,Func<bool>? permit=null)
    {
        ct.ThrowIfCancellationRequested();
        RequirePermit(permit);
        var actor=RequirePrincipal(principal,RacRoles.Administrator);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await RequireActiveAsync(db,actor,Now(),ct);
        var row=await BoundAsync(db,id,memoryId,actor.Id,false,ct);
        var now=Now();var history=await HistoryAsync(db,row,now,ct);
        string status;
        if(row.IssuedUtc>now)throw Conflict();
        if(history.Revoke is not null)status="REVOKED";
        else if(row.ExpiresUtc<=now)status="EXPIRED";
        else if(!await ActiveRecordedSessionAsync(db,row.OwnerId,row.OwnerSessionId,RacRoles.Administrator,now,ct))status="OWNER_UNAVAILABLE";
        else if(await SourceFingerprintAsync(db,row.MemoryId,now,ct)!=row.SourceMetadataSha256)status="STALE_SOURCE";
        else if(!await ActiveAccountAsync(db,row.ReviewerId,RacRoles.RiskReviewer,ct)||
            history.Review is not null&&!await ActiveRecordedSessionAsync(db,row.ReviewerId,history.Review.ActorSessionId,RacRoles.RiskReviewer,now,ct))
            status="REVIEWER_UNAVAILABLE";
        else status=history.Review is null?Awaiting:history.Review.Approved==true?Recorded:Rejected;
        // Serializable protects database state, not the passing of time.
        var boundary=Now();
        await RequireActiveAsync(db,actor,boundary,ct);
        if(history.Revoke is null)
        {
            if(row.ExpiresUtc<=boundary)status="EXPIRED";
            else if(status is Awaiting or Recorded or Rejected)
            {
                if(!await ActiveRecordedSessionAsync(db,row.OwnerId,row.OwnerSessionId,RacRoles.Administrator,boundary,ct))status="OWNER_UNAVAILABLE";
                else if(!await ActiveAccountAsync(db,row.ReviewerId,RacRoles.RiskReviewer,ct)||
                    history.Review is not null&&!await ActiveRecordedSessionAsync(db,row.ReviewerId,history.Review.ActorSessionId,RacRoles.RiskReviewer,boundary,ct))
                    status="REVIEWER_UNAVAILABLE";
            }
        }
        ct.ThrowIfCancellationRequested();RequirePermit(permit);await tx.CommitAsync(ct);
        return new(row.Id,status);
    }

    internal async Task<Receipt> RevokeAsync(ClaimsPrincipal principal,Guid id,Guid memoryId,CancellationToken ct,Func<bool>? permit=null)
    {
        ct.ThrowIfCancellationRequested();
        RequirePermit(permit);
        var actor=RequirePrincipal(principal,RacRoles.Administrator);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await LockAsync(db,"RAC_KNOWLEDGE_RECEIPT:"+id.ToString("N"),ct);
        await RequireActiveAsync(db,actor,Now(),ct);
        var row=await BoundAsync(db,id,memoryId,actor.Id,false,ct);
        var now=Now();var history=await HistoryAsync(db,row,now,ct);
        if(row.IssuedUtc>now||history.Revoke is not null)throw Conflict();
        db.Set<RacKnowledgeAclReceiptEvent>().Add(Event(row,actor,"REVOKE",null,now));
        await db.SaveChangesAsync(ct);
        await RequireActiveAsync(db,actor,Now(),ct);
        ct.ThrowIfCancellationRequested();RequirePermit(permit);await tx.CommitAsync(ct);
        return new(row.Id,"REVOKED");
    }
}
