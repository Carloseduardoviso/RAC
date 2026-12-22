using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

public sealed record BrokerAccountMetadataSnapshot(BrokerAccountProfile Profile, byte[] Version,
    DateTimeOffset CreatedUtc, DateTimeOffset UpdatedUtc);

/// <summary>
/// Internal SQL metadata service. Caller must authenticate and authorize owner.
/// No provider connection, secret store, balances, orders or financial permissions.
/// </summary>
public sealed class BrokerAccountMetadataStore(IDbContextFactory<RacDbContext> factory,
    BrokerAccountDirectoryPolicy policy)
{
    public async Task<IReadOnlyList<BrokerAccountMetadataSnapshot>> ListAsync(Guid ownerId,CancellationToken ct)
    {
        CheckOwner(ownerId);
        await using var db=await factory.CreateDbContextAsync(ct);
        var rows=await db.BrokerAccountMetadata.AsNoTracking().Where(x=>x.OwnerId==ownerId)
            .OrderBy(x=>x.Provider).ThenBy(x=>x.Environment).ThenBy(x=>x.DisplayName).ToListAsync(ct);
        return rows.Select(Snapshot).ToList().AsReadOnly();
    }

    public async Task<BrokerAccountMetadataSnapshot?> GetAsync(Guid ownerId,BrokerAccountScope scope,CancellationToken ct)
    {
        CheckOwner(ownerId);
        ArgumentNullException.ThrowIfNull(scope);
        await using var db=await factory.CreateDbContextAsync(ct);
        var row=await db.BrokerAccountMetadata.AsNoTracking().SingleOrDefaultAsync(x=>
            x.OwnerId==ownerId && x.AccountId==scope.AccountId &&
            x.Provider==scope.Provider && x.Environment==scope.Environment,ct);
        return row is null?null:Snapshot(row);
    }

    public async Task<BrokerAccountMetadataSnapshot> RegisterAsync(Guid ownerId,BrokerAccountScope scope,
        string displayName,string referenceCurrency,CancellationToken ct)
    {
        CheckOwner(ownerId);
        ArgumentNullException.ThrowIfNull(scope);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await LockOwnerAsync(db,ownerId,ct);
        var current=await db.BrokerAccountMetadata.AsNoTracking().Where(x=>x.OwnerId==ownerId).ToListAsync(ct);
        var proposed=policy.Register(current.Select(Profile).ToArray(),scope,displayName,referenceCurrency);
        var now=DateTimeOffset.UtcNow;
        var row=new BrokerAccountMetadataRecord
        {
            AccountId=scope.AccountId, OwnerId=ownerId, Provider=scope.Provider, Environment=scope.Environment,
            DisplayName=proposed.DisplayName, ReferenceCurrency=proposed.ReferenceCurrency,
            State=BrokerAccountState.Disabled, CreatedUtc=now, UpdatedUtc=now
        };
        db.BrokerAccountMetadata.Add(row);
        await SaveAsync(db,ct); // The SQL trigger writes the audit in this same transaction.
        await tx.CommitAsync(ct);
        return Snapshot(row);
    }

    public async Task<BrokerAccountMetadataSnapshot> UpdateAsync(Guid ownerId,BrokerAccountScope scope,
        byte[] expectedVersion,string displayName,string referenceCurrency,BrokerAccountState state,CancellationToken ct)
    {
        CheckOwner(ownerId);
        ArgumentNullException.ThrowIfNull(scope);
        if(expectedVersion is not {Length:8}) throw new ArgumentException("Invalid metadata version.",nameof(expectedVersion));
        var version=expectedVersion.ToArray();
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await LockOwnerAsync(db,ownerId,ct);
        var current=await db.BrokerAccountMetadata.Where(x=>x.OwnerId==ownerId).ToListAsync(ct);
        var proposed=policy.Update(current.Select(Profile).ToArray(),scope,displayName,referenceCurrency,state);
        var row=current.Single(x=>x.AccountId==scope.AccountId);
        if(!row.Version.SequenceEqual(version))
            throw new InvalidOperationException("Account metadata version changed.");
        if(row.DisplayName==proposed.DisplayName && row.ReferenceCurrency==proposed.ReferenceCurrency &&
            row.State==proposed.State)
        {
            await tx.CommitAsync(ct);
            return Snapshot(row);
        }
        row.DisplayName=proposed.DisplayName;
        row.ReferenceCurrency=proposed.ReferenceCurrency;
        row.State=proposed.State;
        var now=DateTimeOffset.UtcNow;
        row.UpdatedUtc=now<=row.UpdatedUtc?row.UpdatedUtc.AddTicks(1):now;
        await SaveAsync(db,ct);
        await tx.CommitAsync(ct);
        return Snapshot(row);
    }

    private static Task LockOwnerAsync(RacDbContext db,Guid ownerId,CancellationToken ct)
    {
        var resource="RAC_BROKER_METADATA_"+ownerId.ToString("N");
        return db.Database.ExecuteSqlInterpolatedAsync(
            $"DECLARE @r int; EXEC @r=sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @r<0 THROW 51030, 'Metadata lock unavailable', 1;",ct);
    }

    private static async Task SaveAsync(RacDbContext db,CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch(DbUpdateConcurrencyException)
        { throw new InvalidOperationException("Account metadata version changed."); }
        catch(DbUpdateException e) when(e.InnerException is SqlException { Number:2601 or 2627 })
        { throw new InvalidOperationException("Account metadata conflict."); }
    }

    private static BrokerAccountProfile Profile(BrokerAccountMetadataRecord x) =>
        new(new BrokerAccountScope(x.AccountId,x.Provider,x.Environment),x.DisplayName,x.ReferenceCurrency,x.State);
    private static BrokerAccountMetadataSnapshot Snapshot(BrokerAccountMetadataRecord x) =>
        new(Profile(x),x.Version.ToArray(),x.CreatedUtc,x.UpdatedUtc);
    private static void CheckOwner(Guid ownerId)
    {
        if(ownerId==Guid.Empty) throw new ArgumentException("Authenticated owner identity required.",nameof(ownerId));
    }
}
