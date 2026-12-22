using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacAgentEventOutboxMigrationTests
{
    private const string Previous="20261222192847_BrokerAccountMetadata";
    private const string Adoption="20261222195000_AgentEventOutboxCheckpoint";
    private static DbContextOptions<RacDbContext> Options()=>new DbContextOptionsBuilder<RacDbContext>()
        .UseSqlServer(new SqlConnectionStringBuilder
        {
            DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_OUTBOX_MIGRATION_"+Guid.NewGuid().ToString("N"),
            IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
        }.ConnectionString).Options;

    private static async Task<bool> TableExists(RacDbContext db)
    {
        await db.Database.OpenConnectionAsync();
        try
        {
            await using var command=db.Database.GetDbConnection().CreateCommand();
            command.CommandText="SELECT CASE WHEN OBJECT_ID(N'dbo.RacAgentEventOutboxCheckpoint',N'U') IS NOT NULL THEN 1 ELSE 0 END";
            return Convert.ToInt32(await command.ExecuteScalarAsync())==1;
        }
        finally{await db.Database.CloseConnectionAsync();}
    }

    [Fact]
    public void Adoption_model_and_generated_script_are_additive_without_runtime_grants()
    {
        using var db=new RacDbContext(Options());
        Assert.Contains(Adoption,db.Database.GetMigrations());
        Assert.False(db.Database.HasPendingModelChanges());
        var migrator=db.GetService<IMigrator>();
        var up=migrator.GenerateScript(Previous,Adoption);
        Assert.Contains("CREATE TABLE [dbo].[RacAgentEventOutboxCheckpoint]",up);
        Assert.Contains("binary(32)",up);
        Assert.Contains("varbinary(max)",up);
        Assert.Contains("CK_Outbox_SchemaVersion",up);
        Assert.Contains("CK_Outbox_Revision",up);
        Assert.Contains("CK_Outbox_Kind",up);
        Assert.Contains("CK_Outbox_Bytes",up);
        Assert.DoesNotContain("GRANT ",up,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP TABLE",up,StringComparison.OrdinalIgnoreCase);
        var down=migrator.GenerateScript(Adoption,Previous);
        Assert.Contains("IF EXISTS",down,StringComparison.OrdinalIgnoreCase);
        Assert.Contains("THROW",down,StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DROP TABLE [dbo].[RacAgentEventOutboxCheckpoint]",down);
    }

    [Fact]
    public async Task Migration_applies_addively_and_empty_rollback_is_allowed()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=new RacDbContext(Options());
        try
        {
            var migrator=db.GetService<IMigrator>();
            await migrator.MigrateAsync(Previous);
            Assert.False(await TableExists(db));
            await migrator.MigrateAsync(Adoption);
            Assert.True(await TableExists(db));
            Assert.Contains(Adoption,await db.Database.GetAppliedMigrationsAsync());
            Assert.Empty(await db.Orders.AsNoTracking().ToListAsync());
            Assert.Empty(await db.TestnetOrders.AsNoTracking().ToListAsync());
            await migrator.MigrateAsync(Previous);
            Assert.False(await TableExists(db));
            Assert.DoesNotContain(Adoption,await db.Database.GetAppliedMigrationsAsync());
            Assert.Contains(Previous,await db.Database.GetAppliedMigrationsAsync());
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }

    [Fact]
    public async Task Migrated_schema_supports_store_and_refuses_nonempty_rollback()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=new RacDbContext(Options());
        try
        {
            var migrator=db.GetService<IMigrator>();
            await migrator.MigrateAsync(Adoption);
            var now=new DateTimeOffset(2026,12,22,12,0,0,TimeSpan.Zero);
            var evt=RacVersionedAgentEvent.Create("rebeca","ana",RacMessageKind.Report,"synthetic",
                Guid.NewGuid(),1,now);
            var initial=RacAgentEventOutbox.Enqueue(RacAgentEventOutbox.Create(evt),evt,now);
            await db.Database.OpenConnectionAsync();
            try
            {
                var connection=(SqlConnection)db.Database.GetDbConnection();
                await using(var tx=(SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable))
                {
                    IRacAgentEventOutboxStore store=new RacSqlAgentEventOutboxStore(connection,tx);
                    Assert.True(store.TryCommit(0,initial));
                    await tx.CommitAsync();
                }
                await using(var tx=(SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable))
                {
                    var state=new RacSqlAgentEventOutboxStore(connection,tx).Read(initial.Key);
                    Assert.Equal(initial.Entries[0],state.Entries[0]);
                    Assert.False(state.ExecutionAuthorized);Assert.False(state.TradingAuthorized);
                    await tx.CommitAsync();
                }
            }
            finally{await db.Database.CloseConnectionAsync();}
            await Assert.ThrowsAsync<SqlException>(()=>migrator.MigrateAsync(Previous));
            Assert.True(await TableExists(db));
            Assert.Contains(Adoption,await db.Database.GetAppliedMigrationsAsync());
            Assert.Empty(await db.Orders.AsNoTracking().ToListAsync());
            Assert.Empty(await db.TestnetOrders.AsNoTracking().ToListAsync());
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }
}