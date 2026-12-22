using System.Data;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacInstrumentCatalogArchiveSqlTests
{
    private static readonly DateTimeOffset Jan = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Feb = Jan.AddMonths(1);
    private static readonly TimeSpan Age = TimeSpan.FromDays(120);
    private static readonly RacInstrumentIdentity Id = new("B3", "DEMO3", RacAssetClass.Equity, "BRL", null);
    private static RacInstrumentRevision First() => new(Id, 1, "synthetic-fixture", new string('A', 64),
        Jan, Jan, Jan, Feb, "synthetic-calendar", 2, 0, 0.01m, 1m, 2);
    private static RacInstrumentRevision Second() => First() with
    {
        Version = 2, SourceEvidenceSha256 = new string('B', 64),
        ObservedUtc = Feb.AddDays(-2), AvailableUtc = Feb.AddDays(1),
        EffectiveFromUtc = Feb, EffectiveUntilUtc = null, PriceTick = 0.02m
    };

    [Fact]
    public async Task Real_sql_archive_replays_historical_watermark_after_backfill()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var db = await Fixture.CreateAsync();
        var store = db.Store();
        Assert.Equal(0, await store.CaptureWatermarkAsync(default));
        var first = await store.AppendAsync(First(), default);
        var watermark = await store.CaptureWatermarkAsync(default);
        Assert.True(first.Inserted);
        Assert.Equal(first.ReceiptId, watermark);
        var historic = await store.ReadAsync(Feb.AddDays(3), watermark, Age, default);
        Assert.Empty(historic.Catalog.Instruments);
        var second = await db.Store().AppendAsync(Second(), default);
        Assert.True(second.ReceiptId > first.ReceiptId);
        var again = await db.Store().ReadAsync(Feb.AddDays(3), watermark, Age, default);
        Assert.Equal(historic.Catalog.EvidenceSha256, again.Catalog.EvidenceSha256);
        Assert.Equal(historic.EvidenceSha256, again.EvidenceSha256);
        Assert.Empty(again.Catalog.Instruments);
        var latest = await db.Store().ReadAsync(Feb.AddDays(3), second.ReceiptId, Age, default);
        Assert.Equal(2, Assert.Single(latest.Catalog.Instruments).Revision.Version);
        Assert.False(latest.TradingAuthorized);
        Assert.False(latest.Catalog.Instruments[0].OperationallyVerified);
        Assert.NotEqual(latest.EvidenceSha256, historic.EvidenceSha256);
        Assert.Equal(second.ReceiptId, latest.RecordedThroughId);
    }

    [Fact]
    public async Task Source_availability_and_half_open_effective_periods_are_respected_in_sql()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var db = await Fixture.CreateAsync();
        var store = db.Store();
        await store.AppendAsync(First(), default);
        var end = await store.AppendAsync(Second(), default);
        var before = await store.ReadAsync(Feb.AddTicks(-1), end.ReceiptId, Age, default);
        Assert.Equal(1, Assert.Single(before.Catalog.Instruments).Revision.Version);
        var exactBoundary = await store.ReadAsync(Feb, end.ReceiptId, Age, default);
        Assert.Empty(exactBoundary.Catalog.Instruments);
        var published = await store.ReadAsync(Feb.AddDays(1), end.ReceiptId, Age, default);
        Assert.Equal(2, Assert.Single(published.Catalog.Instruments).Revision.Version);
        var direct = RacInstrumentCatalog.Build([First(), Second()], Feb.AddDays(1), Age);
        Assert.Equal(direct.EvidenceSha256, published.Catalog.EvidenceSha256);
        Assert.Null(published.Catalog.Resolve(Id with { QuoteCurrency = "USD" }));
    }

    [Fact]
    public async Task Canonical_duplicate_and_concurrent_retry_create_only_one_immutable_receipt()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var db = await Fixture.CreateAsync();
        var revision = First();
        var variant = revision with
        {
            ObservedUtc = revision.ObservedUtc.ToOffset(TimeSpan.FromHours(-4)),
            AvailableUtc = revision.AvailableUtc.ToOffset(TimeSpan.FromHours(-4)),
            EffectiveFromUtc = revision.EffectiveFromUtc.ToOffset(TimeSpan.FromHours(-4)),
            PriceTick = 0.0100m
        };
        var results = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(i => db.Store().AppendAsync(i % 2 == 0 ? revision : variant, default)));
        Assert.Single(results.Where(r => r.Inserted));
        Assert.Single(results.Select(r => r.ReceiptId).Distinct());
        Assert.Single(results.Select(r => r.RevisionSha256).Distinct());
        Assert.Single(results.Select(r => r.RecordedUtc).Distinct());
        Assert.Equal(1L, await db.CountAsync());
        var retry = await db.Store().AppendAsync(revision, default);
        Assert.False(retry.Inserted);
        Assert.Equal(results[0].ReceiptId, retry.ReceiptId);
        Assert.Equal(results[0].RecordedUtc, retry.RecordedUtc);
    }

    [Fact]
    public async Task Same_listing_version_conflict_is_preserved_and_quarantined_only_after_receipt()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var db = await Fixture.CreateAsync();
        var store = db.Store();
        var a = await store.AppendAsync(First(), default);
        var at = Jan.AddDays(2);
        var before = await store.ReadAsync(at, a.ReceiptId, Age, default);
        var b = await store.AppendAsync(First() with
        {
            SourceEvidenceSha256 = new string('C', 64), PriceTick = 0.02m
        }, default);
        Assert.True(b.Inserted);
        Assert.NotEqual(a.RevisionSha256, b.RevisionSha256);
        Assert.Equal(2L, await db.CountAsync());
        var old = await store.ReadAsync(at, a.ReceiptId, Age, default);
        Assert.Single(old.Catalog.Instruments);
        Assert.Equal(before.EvidenceSha256, old.EvidenceSha256);
        var conflicted = await store.ReadAsync(at, b.ReceiptId, Age, default);
        Assert.Empty(conflicted.Catalog.Instruments);
        Assert.Contains("CONFLICTING_VERSION:B3:DEMO3", conflicted.Catalog.Findings);
    }

    [Fact]
    public async Task Invalid_or_future_revision_and_arbitrary_watermark_fail_without_mutation()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var db = await Fixture.CreateAsync();
        var store = db.Store();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.AppendAsync(First() with { PriceTick = -1m }, default));
        DateTimeOffset future = DateTimeOffset.UtcNow.AddDays(10);
        await Assert.ThrowsAsync<ArgumentException>(() => store.AppendAsync(First() with
        {
            AvailableUtc = future, ObservedUtc = future.AddDays(-1)
        }, default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.ReadAsync(Jan, 999, Age, default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.ReadAsync(Jan, -1, Age, default));
        Assert.Equal(0L, await db.CountAsync());
    }

    [Fact]
    public async Task Versioned_ddl_blocks_mutation_and_reader_detects_inconsistent_payload()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var db = await Fixture.CreateAsync();
        var receipt = await db.Store().AppendAsync(First(), default);
        await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(
            "UPDATE rac_catalog.InstrumentRevisions SET Version = 4"));
        await Assert.ThrowsAsync<SqlException>(() => db.ExecuteAsync(
            "DELETE FROM rac_catalog.InstrumentRevisions"));
        Assert.Equal(1L, await db.CountAsync());
        await db.ExecuteAsync("""
            INSERT INTO rac_catalog.InstrumentRevisions
            (RevisionSha256, Market, Symbol, Version, AvailableUtc, RevisionJson)
            VALUES(REPLICATE('F',64),'B3','DEMO3',3,'2026-01-01T00:00:00+00:00',N'{}');
            """);
        var latest = await db.Store().CaptureWatermarkAsync(default);
        Assert.True(latest > receipt.ReceiptId);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            db.Store().ReadAsync(Jan.AddDays(2), latest, Age, default));
        Assert.Single((await db.Store().ReadAsync(Jan.AddDays(2), receipt.ReceiptId, Age, default)).Catalog.Instruments);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string name = "RAC_INSTRUMENT_ARCHIVE_TEST_" + Guid.NewGuid().ToString("N");
        private SqlConnection Connect(string database) => new(new SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\MSSQLLocalDB", InitialCatalog = database,
            IntegratedSecurity = true, TrustServerCertificate = true, Pooling = false,
            ConnectTimeout = 20
        }.ConnectionString);
        public RacInstrumentCatalogArchiveStore Store() => new(() => Connect(name));

        public static async Task<Fixture> CreateAsync()
        {
            var fixture = new Fixture();
            try
            {
                await using (var master = fixture.Connect("master"))
                {
                    await master.OpenAsync();
                    await using var create = master.CreateCommand();
                    create.CommandText = $"CREATE DATABASE [{fixture.name}]";
                    await create.ExecuteNonQueryAsync();
                }
                var directory = new DirectoryInfo(AppContext.BaseDirectory);
                string? ddlPath = null;
                for (var current = directory; current is not null; current = current.Parent)
                {
                    string candidate = Path.Combine(current.FullName, "docs", "sql",
                        "stage11-instrument-archive-v1.sql");
                    if (File.Exists(candidate)) { ddlPath = candidate; break; }
                }
                if (ddlPath is null) throw new FileNotFoundException("Versioned stage11 archive DDL not found.");
                var sql = await File.ReadAllTextAsync(ddlPath);
                foreach (var batch in Regex.Split(sql, @"(?im)^\s*GO\s*$").Where(s => !string.IsNullOrWhiteSpace(s)))
                    await fixture.ExecuteAsync(batch);
                return fixture;
            }
            catch
            {
                await fixture.DisposeAsync();
                throw;
            }
        }

        public async Task ExecuteAsync(string sql)
        {
            await using var connection = Connect(name);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }

        public async Task<long> CountAsync()
        {
            await using var connection = Connect(name);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT_BIG(*) FROM rac_catalog.InstrumentRevisions";
            return (long)(await command.ExecuteScalarAsync())!;
        }

        public async ValueTask DisposeAsync()
        {
            await using var master = Connect("master");
            await master.OpenAsync();
            await using var command = master.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{name}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{name}];
                END
                """;
            await command.ExecuteNonQueryAsync();
        }
    }
}
