using System.Security.Claims;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacLocalModelDraftStoreSqlTests
{
    private const string Endpoint="http://127.0.0.1:11434";
    private const string Migration="20261223160000_LocalModelDraftRevision";
    private const string PriorMigration="20261223150000_LocalChecklistJob";
    private static readonly string PinA=new('a',64),PinB=new('b',64);

    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    private sealed class Fixture:IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options=new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_LOCAL_MODEL_DRAFT_"+
                Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
        public RacUser OwnerA{get;}=User("fixture-owner-a",RacRoles.Administrator);
        public RacUser OwnerB{get;}=User("fixture-owner-b",RacRoles.Administrator);
        public RacUser Operator{get;}=User("fixture-operator",RacRoles.Operator);
        public RacLocalModelDraftStore Store=>new(new Factory(options));
        public RacDbContext Context()=>new(options);
        public async Task SeedAsync()
        {
            await using var db=Context();
            await db.Database.MigrateAsync();
            Assert.Contains(Migration,await db.Database.GetAppliedMigrationsAsync());
            db.Users.AddRange(OwnerA,OwnerB,Operator);
            await db.SaveChangesAsync();
        }
        public async ValueTask DisposeAsync()
        {
            await using var db=Context();
            await db.Database.EnsureDeletedAsync();
        }
    }

    private static RacUser User(string name,string role)=>new()
    {
        Id=Guid.NewGuid(),UserName=name,NormalizedUserName=name.ToUpperInvariant(),
        Role=role,Enabled=true,PasswordHash="synthetic-not-a-password"
    };

    private static ClaimsPrincipal Principal(RacUser user,string scheme="RacSession")=>
        new(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier,user.Id.ToString("D")),
            new Claim(ClaimTypes.Name,user.UserName),
            new Claim(ClaimTypes.Role,user.Role)],scheme));

    private static RacLocalModelDraftStore.DraftModel[] Models()=>
        [new("fixture:1b",PinA,"ANA_CHECKLIST",7000,1200,1024,1),
         new("fixture:3b",PinB,"ANA_CHECKLIST",9000,5000,2048,1)];

    private static RacLocalModelDraftStore.DraftRequest Create(Guid? key=null)=>
        new(key??Guid.NewGuid(),0,"CREATE",Models());

    [Fact]
    public async Task Owner_revisions_are_idempotent_scoped_append_only_and_never_activated()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();await f.SeedAsync();
        var a=Principal(f.OwnerA);var b=Principal(f.OwnerB);
        var first=Create();
        var receipt=await f.Store.SaveAsync(a,first,Endpoint,default);
        Assert.Equal(1,receipt.Revision);Assert.Equal("DRAFT",receipt.State);
        Assert.False(receipt.ActivationAuthorized);Assert.False(receipt.TradingAuthorized);
        Assert.Equal(receipt,await f.Store.SaveAsync(a,first,Endpoint,default));
        // A replay is bound to this exact request incl. endpoint reference.
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Store.SaveAsync(a,first,"http://127.0.0.1:11435",default));
        var replaced=new RacLocalModelDraftStore.DraftRequest(Guid.NewGuid(),1,"REPLACE",
            [new("fixture:1b",PinA,"ANA_CHECKLIST",8000,1200,1024,1)]);
        var second=await f.Store.SaveAsync(a,replaced,Endpoint,default);
        Assert.Equal(2,second.Revision);
        Assert.Equal(receipt,await f.Store.SaveAsync(a,first,Endpoint,default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Store.SaveAsync(a,replaced with{RequestId=Guid.NewGuid()},Endpoint,default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Store.SaveAsync(a,first with{Models=replaced.Models},Endpoint,default));

        var other=await f.Store.SaveAsync(b,first,Endpoint,default);
        Assert.Equal(1,other.Revision);Assert.NotEqual(receipt.Id,other.Id);
        var history=await f.Store.HistoryAsync(a,0,100,default);
        Assert.Equal(new long[]{1,2},history.Select(x=>x.Revision));
        Assert.Single(await f.Store.HistoryAsync(b,0,100,default));
        Assert.Single(await f.Store.HistoryAsync(a,1,1,default));
        var raw=JsonSerializer.Serialize(history);
        Assert.DoesNotContain(PinA,raw);
        Assert.DoesNotContain(PinB,raw);
        Assert.DoesNotContain(Endpoint,raw);
        Assert.DoesNotContain("EndpointSha",raw,StringComparison.OrdinalIgnoreCase);
        Assert.Contains("fixture:1b",raw);
        Assert.Contains("fixture:3b",raw);

        var archived=await f.Store.SaveAsync(a,new(Guid.NewGuid(),2,"ARCHIVE",[]),Endpoint,default);
        Assert.Equal(3,archived.Revision);Assert.Equal("ARCHIVED",archived.State);
        Assert.False(archived.ActivationAuthorized);
        var reopened=await f.Store.SaveAsync(a,new(Guid.NewGuid(),3,"CREATE",Models()),Endpoint,default);
        Assert.Equal(4,reopened.Revision);Assert.Equal("DRAFT",reopened.State);
        await using var db=f.Context();
        Assert.Empty(await db.Orders.ToListAsync());Assert.Empty(await db.TestnetOrders.ToListAsync());
        await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync("UPDATE [rac_ai].[LocalModelDraftRevisions] SET [Revision]=[Revision]"));
        await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync("DELETE FROM [rac_ai].[LocalModelDraftRevisions]"));
    }

    [Fact]
    public async Task Role_or_account_changes_and_invalid_declarations_fail_closed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();await f.SeedAsync();
        var a=Principal(f.OwnerA);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>f.Store.SaveAsync(new ClaimsPrincipal(),Create(),Endpoint,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>f.Store.SaveAsync(Principal(f.Operator),Create(),Endpoint,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>f.Store.SaveAsync(Principal(f.OwnerA,"OtherScheme"),Create(),Endpoint,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>f.Store.HistoryAsync(Principal(f.Operator),0,100,default));
        foreach(var endpoint in new[]{"https://127.0.0.1:11434","http://localhost:11434","http://127.0.0.1:11434/path","http://user@127.0.0.1:11434"})
            await Assert.ThrowsAsync<ArgumentException>(()=>f.Store.SaveAsync(a,Create(),endpoint,default));
        var valid=Models()[0];
        foreach(var invalid in new RacLocalModelDraftStore.DraftModel[][]
        {
            [valid with{Name="fixture:cloud"}],[valid with{Digest="PRIVATE_SENTINEL"}],
            [valid with{Task="OTHER"}],[valid with{QualityBasisPoints=10001}],
            [valid with{LatencyMilliseconds=0}],[valid with{ContextTokens=255}],
            [valid with{CapacitySlots=2}],[valid,valid with{Name=valid.Name.ToUpperInvariant()}],
            Enumerable.Range(0,17).Select(i=>valid with{Name="fixture:"+i}).ToArray()
        })
            await Assert.ThrowsAsync<ArgumentException>(()=>f.Store.SaveAsync(a,Create() with{Models=invalid},Endpoint,default));
        await Assert.ThrowsAsync<ArgumentException>(()=>f.Store.SaveAsync(a,Create() with{Models=[]},Endpoint,default));
        await Assert.ThrowsAsync<ArgumentException>(()=>f.Store.SaveAsync(a,Create() with{RequestId=Guid.Empty},Endpoint,default));
        await Assert.ThrowsAsync<ArgumentException>(()=>f.Store.HistoryAsync(a,0,101,default));
        Assert.Empty(await f.Store.HistoryAsync(a,0,100,default));
        await using(var db=f.Context())
        {
            var owner=await db.Users.SingleAsync(x=>x.Id==f.OwnerA.Id);
            owner.Enabled=false;await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>f.Store.SaveAsync(a,Create(),Endpoint,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>f.Store.HistoryAsync(a,0,100,default));
    }

    [Fact]
    public async Task Concurrent_CAS_allows_one_revision_and_deterministic_retry()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();await f.SeedAsync();
        var a=Principal(f.OwnerA);
        await f.Store.SaveAsync(a,Create(),Endpoint,default);
        var candidate=Enumerable.Range(0,4).Select(i=>new RacLocalModelDraftStore.DraftRequest(
            Guid.NewGuid(),1,"REPLACE",[Models()[0] with{QualityBasisPoints=7100+i}])).ToArray();
        async Task<RacLocalModelDraftStore.Receipt?> Attempt(RacLocalModelDraftStore.DraftRequest request)
        {
            try{return await f.Store.SaveAsync(a,request,Endpoint,default);}
            catch(InvalidOperationException){return null;}
        }
        var outcomes=await Task.WhenAll(candidate.Select(Attempt));
        var winner=Assert.Single(outcomes,x=>x is not null)!;
        Assert.Equal(2,winner.Revision);
        var replay=await f.Store.SaveAsync(a,candidate[Array.IndexOf(outcomes,winner)],Endpoint,default);
        Assert.Equal(winner,replay);
        Assert.Equal(2,(await f.Store.HistoryAsync(a,0,100,default)).Count);
    }

    [Fact]
    public async Task Migration_rollback_refuses_existing_audit_history()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();await f.SeedAsync();
        await f.Store.SaveAsync(Principal(f.OwnerA),Create(),Endpoint,default);
        await using var db=f.Context();
        await Assert.ThrowsAsync<SqlException>(()=>db.GetService<IMigrator>().MigrateAsync(PriorMigration));
        Assert.Contains(Migration,await db.Database.GetAppliedMigrationsAsync());
    }
}
