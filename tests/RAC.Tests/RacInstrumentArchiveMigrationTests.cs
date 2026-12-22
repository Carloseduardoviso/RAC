using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacInstrumentArchiveMigrationTests
{
    private const string Previous = "20261222195000_AgentEventOutboxCheckpoint";
    private const string Adoption = "20261222200000_InstrumentArchive";

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string cs = new SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\MSSQLLocalDB",
            InitialCatalog = "RAC_INSTRUMENT_ADOPTION_TEST_" + Guid.NewGuid().ToString("N"),
            IntegratedSecurity = true, TrustServerCertificate = true, Pooling = false, ConnectTimeout = 20
        }.ConnectionString;
        public RacDbContext Db() => new(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options);
        public RacInstrumentCatalogArchiveStore Store() => new(() => new SqlConnection(cs));
        public async Task<int> ScalarAsync(string sql)
        {
            await using var connection = new SqlConnection(cs);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        public async ValueTask DisposeAsync()
        {
            await using var db = Db();
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public void Model_snapshot_and_migration_script_are_additive_and_do_not_grant_access()
    {
        var fixture = new Fixture();
        using var db = fixture.Db();
        Assert.Contains(Adoption, db.Database.GetMigrations());
        Assert.False(db.Database.HasPendingModelChanges());

        var migrator = db.GetService<IMigrator>();
        var up = migrator.GenerateScript(Previous, Adoption);
        Assert.Contains("CREATE TABLE [rac_catalog].[InstrumentRevisions]", up);
        Assert.Contains("rac_catalog", up);
        Assert.Contains("IDENTITY(1,1)", up);
        Assert.Contains("char(64)", up);
        Assert.Contains("Latin1_General_100_BIN2", up);
        Assert.Contains("nvarchar(4000)", up);
        Assert.Contains("datetimeoffset(7)", up);
        Assert.Contains("DF_InstrumentRevisions_RecordedUtc", up);
        Assert.Contains("PK_InstrumentRevisions", up);
        Assert.Contains("UQ_InstrumentRevisions_Digest", up);
        Assert.Contains("CK_InstrumentRevisions_Digest", up);
        Assert.Contains("CK_InstrumentRevisions_MarketSymbol", up);
        Assert.Contains("CK_InstrumentRevisions_Version", up);
        Assert.Contains("CK_InstrumentRevisions_UTC", up);
        Assert.Contains("CK_InstrumentRevisions_Json", up);
        Assert.Contains("IX_InstrumentRevisions_AvailableReceipt", up);
        Assert.Contains("TR_InstrumentRevisions_AppendOnly", up);
        Assert.DoesNotContain("GRANT ", up, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP TABLE", up, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ALTER ROLE", up, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("INSERT INTO [rac_catalog]", up, StringComparison.OrdinalIgnoreCase);

        var down = migrator.GenerateScript(Adoption, Previous);
        Assert.Contains("TABLOCKX", down, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("HOLDLOCK", down, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("THROW", down, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DROP TABLE [rac_catalog].[InstrumentRevisions]", down);
        Assert.DoesNotContain("DROP SCHEMA", down, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Migration_adds_archive_to_existing_schema_and_empty_rollback_preserves_other_objects()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var fixture = new Fixture();
        await using var db = fixture.Db();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Previous);
        Assert.Equal(0, await fixture.ScalarAsync(
            "SELECT CASE WHEN OBJECT_ID(N'rac_catalog.InstrumentRevisions', N'U') IS NULL THEN 0 ELSE 1 END"));
        // The migration must not assume exclusive ownership of an existing schema.
        await db.Database.ExecuteSqlRawAsync("EXEC(N'CREATE SCHEMA rac_catalog AUTHORIZATION dbo;')");
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE rac_catalog.PreservedFixtureMarker (Id int NOT NULL PRIMARY KEY)");
        await db.Database.ExecuteSqlRawAsync("INSERT INTO rac_catalog.PreservedFixtureMarker (Id) VALUES (1)");

        await migrator.MigrateAsync(Adoption);
        Assert.Contains(Adoption, await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(1, await fixture.ScalarAsync("SELECT COUNT(*) FROM rac_catalog.PreservedFixtureMarker"));
        Assert.Equal(0, await fixture.ScalarAsync("SELECT COUNT(*) FROM rac_catalog.InstrumentRevisions"));
        Assert.Equal(8, await fixture.ScalarAsync(
            "SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'rac_catalog.InstrumentRevisions')"));
        Assert.Equal(5, await fixture.ScalarAsync(
            "SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'rac_catalog.InstrumentRevisions')"));
        Assert.Equal(1, await fixture.ScalarAsync("""
            SELECT COUNT(*) FROM sys.default_constraints
            WHERE parent_object_id=OBJECT_ID(N'rac_catalog.InstrumentRevisions')
              AND name=N'DF_InstrumentRevisions_RecordedUtc'
            """));
        Assert.Equal(1, await fixture.ScalarAsync("""
            SELECT COUNT(*) FROM sys.triggers
            WHERE parent_id=OBJECT_ID(N'rac_catalog.InstrumentRevisions') AND is_disabled=0
              AND name=N'TR_InstrumentRevisions_AppendOnly'
            """));
        Assert.Empty(await db.Orders.AsNoTracking().ToListAsync());
        Assert.Empty(await db.TestnetOrders.AsNoTracking().ToListAsync());

        await migrator.MigrateAsync(Previous);
        Assert.DoesNotContain(Adoption, await db.Database.GetAppliedMigrationsAsync());
        Assert.Contains(Previous, await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(0, await fixture.ScalarAsync(
            "SELECT CASE WHEN OBJECT_ID(N'rac_catalog.InstrumentRevisions', N'U') IS NULL THEN 0 ELSE 1 END"));
        Assert.Equal(1, await fixture.ScalarAsync("SELECT COUNT(*) FROM rac_catalog.PreservedFixtureMarker"));
    }

    [Fact]
    public async Task Migrated_archive_works_with_existing_store_and_nonempty_rollback_is_denied()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var fixture = new Fixture();
        await using var db = fixture.Db();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Adoption);
        var jan = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var id = new RacInstrumentIdentity("B3", "DEMO3", RacAssetClass.Equity, "BRL", null);
        var revision = new RacInstrumentRevision(id, 1, "synthetic-fixture", new string('A', 64),
            jan, jan, jan, null, "synthetic-calendar", 2, 0, 0.01m, 1m, 2);
        var store = fixture.Store();
        var first = await store.AppendAsync(revision, default);
        var duplicate = await fixture.Store().AppendAsync(revision, default);
        Assert.True(first.Inserted);
        Assert.False(duplicate.Inserted);
        Assert.Equal(first.ReceiptId, duplicate.ReceiptId);
        var old = await store.ReadAsync(jan.AddDays(1), first.ReceiptId, TimeSpan.FromDays(5), default);
        Assert.Single(old.Catalog.Instruments);
        var conflict = await store.AppendAsync(revision with { SourceEvidenceSha256 = new string('B', 64),
            PriceTick = 0.02m }, default);
        Assert.True(conflict.ReceiptId > first.ReceiptId);
        var current = await store.ReadAsync(jan.AddDays(1), conflict.ReceiptId, TimeSpan.FromDays(5), default);
        Assert.Empty(current.Catalog.Instruments);
        Assert.Contains("CONFLICTING_VERSION:B3:DEMO3", current.Catalog.Findings);
        Assert.False(current.TradingAuthorized);

        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
            "UPDATE rac_catalog.InstrumentRevisions SET Version=4"));
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
            "DELETE FROM rac_catalog.InstrumentRevisions"));
        await Assert.ThrowsAsync<SqlException>(() => migrator.MigrateAsync(Previous));
        Assert.Contains(Adoption, await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(2, await fixture.ScalarAsync("SELECT COUNT(*) FROM rac_catalog.InstrumentRevisions"));
        var replay = await fixture.Store().ReadAsync(jan.AddDays(1), first.ReceiptId, TimeSpan.FromDays(5), default);
        Assert.Equal(old.EvidenceSha256, replay.EvidenceSha256);
        Assert.Single(replay.Catalog.Instruments);
        Assert.Empty(await db.Orders.AsNoTracking().ToListAsync());
        Assert.Empty(await db.TestnetOrders.AsNoTracking().ToListAsync());
    }
}
