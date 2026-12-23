using System.Data;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace RAC.Infrastructure;

// One minimal receipt per department. Not a grant, history of membership,
// immutable graph archive, proof of origin, or source of operational authority.
internal sealed class RacBrainDepartmentGraphReceiptRecord
{
    public string DepartmentId {get;set;}="";
    public string OriginSha256 {get;set;}="";
    public int MemberCount {get;set;}
    public DateTimeOffset ObservedUtc {get;set;}
}

internal sealed class RacBrainDepartmentGraphReceiptStore(IDbContextFactory<RacDbContext> factory)
{
    private const string Migration="20261223030000_BrainDepartmentGraphReceipt";
    private const int MaximumReceipts=500;

    internal async Task<RacBrainOwnerGraphAccess.ReceiptComparison> CompareAsync(ClaimsPrincipal principal,
        string departmentId,int limit,bool capture,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var owner=RacBrainDepartmentGraphReader.RequirePrincipal(principal);
        RacBrainDepartmentGraphReader.ValidateRequest(departmentId,limit);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);

        await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,DateTimeOffset.UtcNow,ct);
        if(capture)
        {
            // Serialize capture across departments to enforce the global cap,
            // including competing first captures. Reads take no application lock.
            await db.Database.ExecuteSqlRawAsync(
                "DECLARE @r int; EXEC @r = sp_getapplock @Resource = 'RAC_BRAIN_DEPARTMENT_RECEIPT', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @r < 0 THROW 51001, 'Brain receipt lock unavailable', 1;",ct);
        }
        var metadata=await RacBrainDepartmentGraphReader.ReadRegistryWithinTransactionAsync(db,owner,departmentId,limit,ct);
        var applied=await db.Database.GetAppliedMigrationsAsync(ct);
        if(!applied.Contains(Migration,StringComparer.Ordinal))
            throw new InvalidOperationException("Brain receipt schema is unavailable.");

        var current=new RacBrainOwnerGraphAccess.RegistryReceipt(metadata.OriginSha256,metadata.Members.Length,metadata.ObservedUtc);
        var query=db.BrainDepartmentGraphReceipts.Where(x=>x.DepartmentId==departmentId);
        var previous=await (capture?query:query.AsNoTracking()).SingleOrDefaultAsync(ct);
        if(previous is not null)
        {
            if(previous.DepartmentId!=departmentId||previous.OriginSha256 is not {Length:64}||
                !previous.OriginSha256.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F')||
                previous.MemberCount is <0 or >500||previous.ObservedUtc==default||
                previous.ObservedUtc.Offset!=TimeSpan.Zero||previous.ObservedUtc>current.ObservedUtc||
                (previous.OriginSha256==current.OriginSha256&&previous.MemberCount!=current.MemberCount))
                throw new InvalidOperationException("Conflicting brain receipt metadata.");
        }

        var status=previous is null?"NO_RECEIPT":
            previous.OriginSha256==current.OriginSha256?"MATCH":"CHANGED";
        bool changed=false;
        if(capture&&status!="MATCH")
        {
            var population=await db.BrainDepartmentGraphReceipts.Take(MaximumReceipts+1).CountAsync(ct);
            if(population>MaximumReceipts||(previous is null&&population>=MaximumReceipts))
                throw new InvalidOperationException("Brain receipt storage capacity exceeded.");
            if(previous is null)
            {
                previous=new RacBrainDepartmentGraphReceiptRecord{DepartmentId=departmentId};
                db.BrainDepartmentGraphReceipts.Add(previous);
            }
            previous.OriginSha256=current.OriginSha256;
            previous.MemberCount=current.MemberCount;
            previous.ObservedUtc=current.ObservedUtc;
            await db.SaveChangesAsync(ct);
            status="MATCH";changed=true;
        }

        // The Serializable transaction still holds the source/scope locks from
        // the canonical reader. Recheck active owner and expiry immediately
        // before commit even if saving, locking or reading took time.
        await RacBrainDepartmentGraphReader.RequireActiveOwnerAsync(db,owner.OwnerId,owner.SessionId,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();
        var receipt=previous is null?null:new RacBrainOwnerGraphAccess.RegistryReceipt(previous.OriginSha256,previous.MemberCount,previous.ObservedUtc);
        await tx.CommitAsync(ct);
        return new(departmentId,status,current,receipt,changed);
    }
}
