using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

public sealed record BrokerAccountMetadataSnapshot(BrokerAccountProfile Profile, byte[] Version,
    DateTimeOffset CreatedUtc, DateTimeOffset UpdatedUtc);

public sealed record BrokerAccountPublicFeedSnapshot(bool Enabled,IReadOnlyList<MarketQuote> Quotes);

/// <summary>
/// Internal SQL metadata service. Existing trusted internal callers authenticate their owner.
/// HTTP owner calls supply a current-session boundary exercised within the same serializable
/// transaction as metadata reads, writes and trigger audit. No provider connection, secret
/// store, balances, orders or financial permissions.
/// </summary>
public sealed class BrokerAccountMetadataStore(IDbContextFactory<RacDbContext> factory,
    BrokerAccountDirectoryPolicy policy)
{
    public async Task<IReadOnlyList<BrokerAccountMetadataSnapshot>> ListAsync(Guid ownerId,CancellationToken ct)
    {
        CheckOwner(ownerId);
        await using var db=await factory.CreateDbContextAsync(ct);
        return await ListCoreAsync(db,ownerId,ct);
    }

    public Task<IReadOnlyList<BrokerAccountMetadataSnapshot>> ListForOwnerAsync(Guid ownerId,
        Func<RacDbContext,CancellationToken,Task> requireCurrentOwner,CancellationToken ct)
        =>ReadForOwnerAsync(ownerId,requireCurrentOwner,(db,token)=>ListCoreAsync(db,ownerId,token),ct);

    private static async Task<IReadOnlyList<BrokerAccountMetadataSnapshot>> ListCoreAsync(
        RacDbContext db,Guid ownerId,CancellationToken ct)
    {
        var rows=await db.BrokerAccountMetadata.AsNoTracking().Where(x=>x.OwnerId==ownerId)
            .OrderBy(x=>x.Provider).ThenBy(x=>x.Environment).ThenBy(x=>x.DisplayName).ToListAsync(ct);
        return rows.Select(Snapshot).ToList().AsReadOnly();
    }

    public async Task<BrokerAccountMetadataSnapshot?> GetAsync(Guid ownerId,BrokerAccountScope scope,CancellationToken ct)
    {
        CheckOwner(ownerId);
        ArgumentNullException.ThrowIfNull(scope);
        await using var db=await factory.CreateDbContextAsync(ct);
        return await GetCoreAsync(db,ownerId,scope,ct);
    }

    public Task<BrokerAccountMetadataSnapshot?> GetForOwnerAsync(Guid ownerId,BrokerAccountScope scope,
        Func<RacDbContext,CancellationToken,Task> requireCurrentOwner,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return ReadForOwnerAsync(ownerId,requireCurrentOwner,(db,token)=>GetCoreAsync(db,ownerId,scope,token),ct);
    }

    private static async Task<BrokerAccountMetadataSnapshot?> GetCoreAsync(
        RacDbContext db,Guid ownerId,BrokerAccountScope scope,CancellationToken ct)
    {
        var row=await db.BrokerAccountMetadata.AsNoTracking().SingleOrDefaultAsync(x=>
            x.OwnerId==ownerId && x.AccountId==scope.AccountId &&
            x.Provider==scope.Provider && x.Environment==scope.Environment,ct);
        return row is null?null:Snapshot(row);
    }

    public Task VerifyOwnerAsync(Guid ownerId,Func<RacDbContext,CancellationToken,Task> requireCurrentOwner,
        CancellationToken ct)
        =>ReadForOwnerAsync(ownerId,requireCurrentOwner,(_,_)=>Task.FromResult(true),ct);

    public Task<BrokerAccountPublicFeedSnapshot?> ReadPublicFeedForOwnerAsync(Guid ownerId,BrokerAccountScope scope,
        Func<RacDbContext,CancellationToken,Task> requireCurrentOwner,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return ReadForOwnerAsync<BrokerAccountPublicFeedSnapshot?>(ownerId,requireCurrentOwner,async(db,token)=>
        {
            var row=await GetCoreAsync(db,ownerId,scope,token);
            if(row is null)return null;
            var enabled=scope.Provider=="BINANCE"&&scope.Environment==BrokerEnvironment.Paper&&
                row.Profile.State==BrokerAccountState.PaperPublicReadEnabled&&policy.Providers.Any(p=>
                    p.Provider==scope.Provider&&p.Environment==scope.Environment&&
                    p.RegisteredCapabilities.HasFlag(BrokerCapability.PublicReferenceQuotes));
            // Same owner/metadata snapshot, bounded already-collected reference cache only.
            // No adapter, credentials, balance or financial permission.
            MarketQuote[] quotes=enabled
                ? await db.MarketQuotes.AsNoTracking().Take(RacMarketSymbols.Supported.Length+1).ToArrayAsync(token)
                : [];
            return new BrokerAccountPublicFeedSnapshot(enabled,Array.AsReadOnly(quotes));
        },ct);
    }

    private async Task<TResult> ReadForOwnerAsync<TResult>(Guid ownerId,
        Func<RacDbContext,CancellationToken,Task> requireCurrentOwner,
        Func<RacDbContext,CancellationToken,Task<TResult>> read,CancellationToken ct)
    {
        CheckOwner(ownerId);
        ArgumentNullException.ThrowIfNull(requireCurrentOwner);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await requireCurrentOwner(db,ct);
        var snapshot=await read(db,ct);
        await requireCurrentOwner(db,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        ct.ThrowIfCancellationRequested();
        return snapshot;
    }

    public Task<BrokerAccountMetadataSnapshot> RegisterAsync(Guid ownerId,BrokerAccountScope scope,
        string displayName,string referenceCurrency,CancellationToken ct)
        =>RegisterCoreAsync(ownerId,scope,displayName,referenceCurrency,null,ct);

    public Task<BrokerAccountMetadataSnapshot> RegisterForOwnerAsync(Guid ownerId,BrokerAccountScope scope,
        string displayName,string referenceCurrency,
        Func<RacDbContext,CancellationToken,Task> requireCurrentOwner,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(requireCurrentOwner);
        return RegisterCoreAsync(ownerId,scope,displayName,referenceCurrency,requireCurrentOwner,ct);
    }

    private async Task<BrokerAccountMetadataSnapshot> RegisterCoreAsync(Guid ownerId,BrokerAccountScope scope,
        string displayName,string referenceCurrency,
        Func<RacDbContext,CancellationToken,Task>? requireCurrentOwner,CancellationToken ct)
    {
        CheckOwner(ownerId);
        ArgumentNullException.ThrowIfNull(scope);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await LockOwnerAsync(db,ownerId,ct);
        if(requireCurrentOwner is not null)await requireCurrentOwner(db,ct);
        var current=await db.BrokerAccountMetadata.AsNoTracking().Where(x=>x.OwnerId==ownerId).ToListAsync(ct);
        if(requireCurrentOwner is not null)await requireCurrentOwner(db,ct);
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
        var receipt=Snapshot(row);
        if(requireCurrentOwner is not null)await requireCurrentOwner(db,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return receipt;
    }

    public Task<BrokerAccountMetadataSnapshot> UpdateAsync(Guid ownerId,BrokerAccountScope scope,
        byte[] expectedVersion,string displayName,string referenceCurrency,BrokerAccountState state,CancellationToken ct)
        =>UpdateCoreAsync(ownerId,scope,expectedVersion,displayName,referenceCurrency,state,null,ct);

    public Task<BrokerAccountMetadataSnapshot> UpdateForOwnerAsync(Guid ownerId,BrokerAccountScope scope,
        byte[] expectedVersion,string displayName,string referenceCurrency,BrokerAccountState state,
        Func<RacDbContext,CancellationToken,Task> requireCurrentOwner,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(requireCurrentOwner);
        return UpdateCoreAsync(ownerId,scope,expectedVersion,displayName,referenceCurrency,state,requireCurrentOwner,ct);
    }

    private async Task<BrokerAccountMetadataSnapshot> UpdateCoreAsync(Guid ownerId,BrokerAccountScope scope,
        byte[] expectedVersion,string displayName,string referenceCurrency,BrokerAccountState state,
        Func<RacDbContext,CancellationToken,Task>? requireCurrentOwner,CancellationToken ct)
    {
        CheckOwner(ownerId);
        ArgumentNullException.ThrowIfNull(scope);
        if(expectedVersion is not {Length:8}) throw new ArgumentException("Invalid metadata version.",nameof(expectedVersion));
        var version=expectedVersion.ToArray();
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await LockOwnerAsync(db,ownerId,ct);
        if(requireCurrentOwner is not null)await requireCurrentOwner(db,ct);
        var current=await db.BrokerAccountMetadata.Where(x=>x.OwnerId==ownerId).ToListAsync(ct);
        if(requireCurrentOwner is not null)await requireCurrentOwner(db,ct);
        // Missing/cross-scope owner HTTP requests retain identical 404 behavior.
        // This scope check is now inside the same transaction as the write.
        if(requireCurrentOwner is not null&&!current.Any(x=>x.AccountId==scope.AccountId&&
            x.Provider==scope.Provider&&x.Environment==scope.Environment))
            throw new KeyNotFoundException("Broker metadata not found.");
        var proposed=policy.Update(current.Select(Profile).ToArray(),scope,displayName,referenceCurrency,state);
        var row=current.Single(x=>x.AccountId==scope.AccountId);
        if(!row.Version.SequenceEqual(version))
            throw new InvalidOperationException("Account metadata version changed.");
        if(row.DisplayName!=proposed.DisplayName || row.ReferenceCurrency!=proposed.ReferenceCurrency ||
            row.State!=proposed.State)
        {
            row.DisplayName=proposed.DisplayName;
            row.ReferenceCurrency=proposed.ReferenceCurrency;
            row.State=proposed.State;
            var now=DateTimeOffset.UtcNow;
            row.UpdatedUtc=now<=row.UpdatedUtc?row.UpdatedUtc.AddTicks(1):now;
            await SaveAsync(db,ct);
        }
        var receipt=Snapshot(row);
        // Expiry during a write or a no-op must suppress success. If a row
        // was saved (including trigger audit), disposal rolls it back.
        if(requireCurrentOwner is not null)await requireCurrentOwner(db,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return receipt;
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
