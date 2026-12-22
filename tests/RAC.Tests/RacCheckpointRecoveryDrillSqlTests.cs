using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api.Models;
using RAC.Api.Services;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using Xunit.Abstractions;

namespace RAC.Tests;

public sealed class RacCheckpointRecoveryDrillSqlTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Restored_checkpoint_measures_data_loss_and_preserves_risk_lock_after_engine_recreation()
    {
        if (!OperatingSystem.IsWindows()) return;

        var suffix = Guid.NewGuid().ToString("N");
        var source = "RAC_RPO_DRILL_SRC_" + suffix;
        var target = "RAC_RPO_DRILL_DST_" + suffix;
        const string localMaster = @"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Pooling=False";
        var directory = Directory.CreateTempSubdirectory("rac-checkpoint-recovery-");
        var backup = Path.Combine(directory.FullName, "source.bak");
        const string riskReason = "Synthetic checkpoint recovery risk lock";
        string Q(string value) => "N'" + value.Replace("'", "''") + "'";
        DbContextOptions<RacDbContext> Options(string database) => new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(localMaster.Replace("Database=master", "Database=" + database)).Options;
        static string Digest(string json) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));

        await using var sql = new SqlConnection(localMaster);
        await sql.OpenAsync();
        async Task Execute(string commandText)
        {
            await using var command = new SqlCommand(commandText, sql) { CommandTimeout = 120 };
            await command.ExecuteNonQueryAsync();
        }

        var simulatorState = new RacSimulator(new RiskPolicy()).ExportState() with
        {
            Tick = 17, Running = true, RiskLocked = true, RiskMessage = riskReason, PendingEvents = []
        };
        var expectedJson = JsonSerializer.Serialize(simulatorState);
        DateTimeOffset backedCheckpointUtc;
        DateTimeOffset lastKnownUtc;
        try
        {
            await using (var seed = new RacDbContext(Options(source)))
            {
                await seed.Database.MigrateAsync();
                backedCheckpointUtc = DateTimeOffset.UtcNow;
                seed.SimulationCheckpoints.Add(new SimulationCheckpoint
                {
                    StateJson = expectedJson, Tick = simulatorState.Tick, UpdatedUtc = backedCheckpointUtc
                });
                seed.RiskLocks.Add(new RiskLock { Reason = riskReason });
                await seed.SaveChangesAsync();
                Assert.Empty(await seed.Orders.ToArrayAsync());
                Assert.Empty(await seed.TestnetOrders.ToArrayAsync());
            }

            await Execute($"BACKUP DATABASE [{source}] TO DISK={Q(backup)} WITH INIT, COPY_ONLY, CHECKSUM");
            await using (var sourceAfterBackup = new RacDbContext(Options(source)))
            {
                var checkpoint = await sourceAfterBackup.SimulationCheckpoints.SingleAsync();
                lastKnownUtc = DateTimeOffset.UtcNow;
                checkpoint.Tick = 20;
                checkpoint.StateJson = JsonSerializer.Serialize(simulatorState with { Tick = 20 });
                checkpoint.UpdatedUtc = lastKnownUtc;
                await sourceAfterBackup.SaveChangesAsync();
            }

            // Incident time is an observed drill timestamp after the last acknowledged commit.
            var incidentUtc = DateTimeOffset.UtcNow;
            var recoveryTimer = Stopwatch.StartNew();
            await Execute($"RESTORE VERIFYONLY FROM DISK={Q(backup)} WITH CHECKSUM");
            var moves = new List<string>();
            await using (var command = new SqlCommand($"RESTORE FILELISTONLY FROM DISK={Q(backup)}", sql))
            await using (var reader = await command.ExecuteReaderAsync())
                while (await reader.ReadAsync())
                    moves.Add("MOVE " + Q(reader.GetString(0)) + " TO " +
                        Q(Path.Combine(directory.FullName, $"recovered-{moves.Count}.db")));
            Assert.True(moves.Count >= 2);
            await Execute($"RESTORE DATABASE [{target}] FROM DISK={Q(backup)} WITH CHECKSUM, RECOVERY, {string.Join(", ", moves)}");
            await Execute($"DBCC CHECKDB([{target}]) WITH NO_INFOMSGS, ALL_ERRORMSGS");

            var factory = new Factory(Options(target));
            // Recreate the real persistent engine twice over only the restored database.
            for (var restart = 0; restart < 2; restart++)
            {
                var engine = new RacPersistentEngine(factory, new RacSimulator(new RiskPolicy()),
                    NullLogger<RacPersistentEngine>.Instance);
                var snapshot = await engine.SnapshotAsync(CancellationToken.None);
                Assert.False(snapshot.Running);
                Assert.True(snapshot.RiskLocked);
                Assert.Equal(17, snapshot.Tick);
                await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync(CancellationToken.None));
                await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ResetAsync(CancellationToken.None));
            }
            await using (var restored = factory.CreateDbContext())
            {
                var checkpoint = await restored.SimulationCheckpoints.AsNoTracking().SingleAsync();
                var riskLock = await restored.RiskLocks.AsNoTracking().SingleAsync();
                Assert.Equal(17, checkpoint.Tick);
                Assert.Equal(backedCheckpointUtc, checkpoint.UpdatedUtc);
                Assert.Equal(expectedJson, checkpoint.StateJson);
                Assert.True(riskLock.Active);
                Assert.Equal(riskReason, riskLock.Reason);
                Assert.Empty(await restored.Orders.ToArrayAsync());
                Assert.Empty(await restored.TestnetOrders.ToArrayAsync());
                recoveryTimer.Stop();

                var result = RacRecoveryObjectiveAssessment.Assess(new(
                    incidentUtc, lastKnownUtc, checkpoint.UpdatedUtc, 20, checkpoint.Tick,
                    Digest(expectedJson), Digest(checkpoint.StateJson), recoveryTimer.Elapsed,
                    true, true, riskLock.Active, true), TimeSpan.FromHours(24), TimeSpan.FromHours(1));

                Assert.True(result.IsolatedObjectivesMet);
                Assert.Equal(3, result.UnrecoveredTicks);
                Assert.False(result.OperationalHomologation);
                output.WriteLine("ISOLATED_CHECKPOINT_RECOVERY_OK checkpoint_tick={0} last_known_tick=20 lost_ticks={1} checkpoint_age_seconds={2:F3} recovery_seconds={3:F3} sha256={4}",
                    checkpoint.Tick, result.UnrecoveredTicks, result.RecoveryPointAge.TotalSeconds, result.RecoveryDuration.TotalSeconds, Digest(checkpoint.StateJson));
            }

            await using (var original = new RacDbContext(Options(source)))
            {
                Assert.Equal(20, (await original.SimulationCheckpoints.SingleAsync()).Tick);
                Assert.Empty(await original.Orders.ToArrayAsync());
                Assert.Empty(await original.TestnetOrders.ToArrayAsync());
            }
        }
        finally
        {
            foreach (var database in new[] { target, source })
                await Execute($"IF DB_ID({Q(database)}) IS NOT NULL BEGIN ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]; END");
            directory.Delete(true);
            foreach (var database in new[] { target, source })
            {
                await using var check = new SqlCommand($"SELECT DB_ID({Q(database)})", sql);
                Assert.Equal(DBNull.Value, await check.ExecuteScalarAsync());
            }
            output.WriteLine("ISOLATED_SQL_AND_FILES_CLEANUP_OK");
        }
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }
}
