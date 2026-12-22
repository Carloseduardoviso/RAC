using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class BrokerAccountMetadataStoreSqlTests
{
    [Fact]
    public async Task Isolated_localdb_persists_scoped_metadata_concurrency_and_append_only_audit()
    {
        if (!OperatingSystem.IsWindows()) return;
        var database="RAC_BROKER_METADATA_TEST_"+Guid.NewGuid().ToString("N");
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database="+database+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        var policy=new BrokerAccountDirectoryPolicy(new BrokerPublicMarketRegistry([new Adapter()]),
        [
            new("BINANCE",BrokerEnvironment.Paper,BrokerCapability.PublicReferenceQuotes),
            new("BINANCE",BrokerEnvironment.Testnet,BrokerCapability.SymbolFilters),
            new("BINANCE",BrokerEnvironment.Real,BrokerCapability.PrivateBalances)
        ]);
        var store=new BrokerAccountMetadataStore(factory,policy);
        var owner=Guid.NewGuid();
        var other=Guid.NewGuid();
        var paper=new BrokerAccountScope(Guid.NewGuid(),"BINANCE",BrokerEnvironment.Paper);
        var testnet=new BrokerAccountScope(Guid.NewGuid(),"BINANCE",BrokerEnvironment.Testnet);
        try
        {
            await using(var db=new RacDbContext(options)) await db.Database.MigrateAsync();
            var a=await store.RegisterAsync(owner,paper," Alpha ","BRL",default);
            Assert.Equal(BrokerAccountState.Disabled,a.Profile.State);
            Assert.Equal(8,a.Version.Length);
            Assert.Equal("Alpha",a.Profile.DisplayName);
            Assert.Null(await store.GetAsync(other,paper,default));
            Assert.Null(await store.GetAsync(owner,new BrokerAccountScope(paper.AccountId,"BINANCE",BrokerEnvironment.Real),default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.RegisterAsync(other,paper,"Crossed","BRL",default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.RegisterAsync(owner,
                new BrokerAccountScope(Guid.NewGuid(),"BINANCE",BrokerEnvironment.Paper),"alpha","BRL",default));

            var b=await store.RegisterAsync(owner,testnet,"Alpha","BRL",default);
            var otherPaper=new BrokerAccountScope(Guid.NewGuid(),"BINANCE",BrokerEnvironment.Paper);
            await store.RegisterAsync(other,otherPaper,"Alpha","BRL",default);
            Assert.Equal(2,(await store.ListAsync(owner,default)).Count);
            Assert.Single(await store.ListAsync(other,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.UpdateAsync(owner,testnet,b.Version,
                "Alpha","BRL",BrokerAccountState.PaperPublicReadEnabled,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.UpdateAsync(owner,
                new BrokerAccountScope(paper.AccountId,"BINANCE",BrokerEnvironment.Real),a.Version,
                "Crossed","BRL",BrokerAccountState.Disabled,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.UpdateAsync(other,paper,a.Version,
                "Crossed","BRL",BrokerAccountState.Disabled,default));
            var updated=await store.UpdateAsync(owner,paper,a.Version,"Renamed","USDT",
                BrokerAccountState.PaperPublicReadEnabled,default);
            Assert.Equal(paper,updated.Profile.Scope);
            Assert.Equal(BrokerAccountState.PaperPublicReadEnabled,updated.Profile.State);
            Assert.NotEqual(a.Version,updated.Version);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.UpdateAsync(owner,paper,a.Version,
                "Stale","BRL",BrokerAccountState.Disabled,default));
            var noChange=await store.UpdateAsync(owner,paper,updated.Version,"Renamed","USDT",
                BrokerAccountState.PaperPublicReadEnabled,default);
            Assert.Equal(updated.Version,noChange.Version);

            async Task<bool> RaceRegister()
            {
                try
                {
                    await store.RegisterAsync(owner,new BrokerAccountScope(Guid.NewGuid(),"BINANCE",BrokerEnvironment.Paper),
                        "Race","BRL",default);
                    return true;
                }
                catch(ArgumentException){return false;}
                catch(InvalidOperationException){return false;}
            }
            Assert.Single(await Task.WhenAll(RaceRegister(),RaceRegister()),x=>x);

            await using(var db=new RacDbContext(options))
            {
                var events=await db.BrokerAccountMetadataEvents.AsNoTracking()
                    .Where(e=>e.AccountId==paper.AccountId).OrderBy(e=>e.Id).ToListAsync();
                Assert.Equal(2,events.Count);
                Assert.Equal("CREATED",events[0].Operation);
                Assert.Null(events[0].PreviousDisplayName);
                Assert.Equal("Alpha",events[0].DisplayName);
                Assert.Equal("UPDATED",events[1].Operation);
                Assert.Equal("Alpha",events[1].PreviousDisplayName);
                Assert.Equal("Renamed",events[1].DisplayName);
                Assert.Equal(owner,events[1].OwnerId);
                Assert.Equal(5,await db.BrokerAccountMetadataEvents.CountAsync());
                Assert.Equal(4,await db.BrokerAccountMetadata.CountAsync());
                await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE rac.BrokerAccountMetadata SET OwnerId={other} WHERE AccountId={paper.AccountId}"));
                await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE rac.BrokerAccountMetadata SET State=2 WHERE AccountId={testnet.AccountId}"));
                await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                    $"DELETE FROM rac.BrokerAccountMetadata WHERE AccountId={paper.AccountId}"));
                await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE rac.BrokerAccountMetadataEvents SET DisplayName='Tampered' WHERE AccountId={paper.AccountId}"));
                await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                    $"DELETE FROM rac.BrokerAccountMetadataEvents WHERE AccountId={paper.AccountId}"));
                var duplicate=await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO rac.BrokerAccountMetadata(AccountId,OwnerId,Provider,Environment,DisplayName,ReferenceCurrency,State,CreatedUtc,UpdatedUtc) VALUES ({Guid.NewGuid()},{owner},'BINANCE',1,'renamed','BRL',1,SYSUTCDATETIME(),SYSUTCDATETIME())"));
                Assert.Contains(duplicate.Number,new[]{2601,2627});
                var active=await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO rac.BrokerAccountMetadata(AccountId,OwnerId,Provider,Environment,DisplayName,ReferenceCurrency,State,CreatedUtc,UpdatedUtc) VALUES ({Guid.NewGuid()},{owner},'BINANCE',1,'Blocked-active','BRL',2,SYSUTCDATETIME(),SYSUTCDATETIME())"));
                Assert.Equal(51032,active.Number);
                Assert.Equal(4,await db.BrokerAccountMetadata.CountAsync());
                Assert.Equal(5,await db.BrokerAccountMetadataEvents.CountAsync());
            }
            await using(var db=new RacDbContext(options))
            {
                var rollback=await Assert.ThrowsAsync<SqlException>(()=>db.GetService<IMigrator>()
                    .MigrateAsync("20261222192054_OrganizationLeadershipProposalEvidence"));
                Assert.Equal(51034,rollback.Number);
                Assert.Contains("20261222192847_BrokerAccountMetadata",await db.Database.GetAppliedMigrationsAsync());
                Assert.Equal(5,await db.BrokerAccountMetadataEvents.CountAsync());
            }

            // These principals and grants exist only in this disposable LocalDB fixture.
            // The trigger can write via ownership chaining even though the caller
            // has no permission to forge an audit event directly.
            await using(var db=new RacDbContext(options))
            {
                await db.Database.ExecuteSqlRawAsync("""
                    CREATE USER [BrokerMetadataFixture] WITHOUT LOGIN;
                    GRANT INSERT ON OBJECT::rac.BrokerAccountMetadata TO [BrokerMetadataFixture];
                    DENY INSERT, UPDATE, DELETE ON OBJECT::rac.BrokerAccountMetadataEvents TO [BrokerMetadataFixture];
                    """);
                var fixtureAccount=Guid.NewGuid();
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    EXECUTE AS USER='BrokerMetadataFixture';
                    BEGIN TRY
                        INSERT INTO rac.BrokerAccountMetadata
                            (AccountId,OwnerId,Provider,Environment,DisplayName,ReferenceCurrency,State,CreatedUtc,UpdatedUtc)
                        VALUES ({fixtureAccount},{owner},'BINANCE',1,'Restricted-fixture','BRL',1,SYSUTCDATETIME(),SYSUTCDATETIME());
                        REVERT;
                    END TRY
                    BEGIN CATCH
                        REVERT;
                        THROW;
                    END CATCH;
                    """);
                var recorded=await db.BrokerAccountMetadataEvents.AsNoTracking().SingleAsync(e=>e.AccountId==fixtureAccount);
                Assert.Equal("CREATED",recorded.Operation);
                var forged=await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""
                    EXECUTE AS USER='BrokerMetadataFixture';
                    BEGIN TRY
                        INSERT INTO rac.BrokerAccountMetadataEvents
                            (AccountId,OwnerId,Provider,Environment,Operation,DisplayName,ReferenceCurrency,State,RecordedUtc)
                        VALUES ({fixtureAccount},{owner},'BINANCE',1,'CREATED','Forged','BRL',1,SYSUTCDATETIME());
                        REVERT;
                    END TRY
                    BEGIN CATCH
                        REVERT;
                        THROW;
                    END CATCH;
                    """));
                Assert.Equal(229,forged.Number);
                Assert.Equal(1,await db.BrokerAccountMetadataEvents.CountAsync(e=>e.AccountId==fixtureAccount));
                Assert.Equal(6,await db.BrokerAccountMetadataEvents.CountAsync());
            }
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    private sealed class Adapter : IBrokerPublicMarketAdapter
    {
        public string Provider=>"BINANCE";
        public BrokerEnvironment Environment=>BrokerEnvironment.Paper;
        public Task<BrokerPublicMarketSnapshot> ReadSnapshotAsync(CancellationToken ct) =>
            throw new InvalidOperationException("Metadata store must not call any provider.");
    }
}
