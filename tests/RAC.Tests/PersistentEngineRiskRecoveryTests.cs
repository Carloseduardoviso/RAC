using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api.Models;
using RAC.Api.Services;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class PersistentEngineRiskRecoveryTests
{
    [Fact]
    public async Task Persisted_lock_survives_engine_recreation_and_rejects_start_and_reset()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = "RAC_ENGINE_RECOVERY_TEST_" + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=" + name +
                ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        var factory = new Factory(options);
        var state = new RacSimulator(new RiskPolicy()).ExportState() with
        {
            Running = true, RiskLocked = true, RiskMessage = "Synthetic recovery lock",
            PendingEvents = []
        };
        var json = JsonSerializer.Serialize(state);
        try
        {
            await using (var db = factory.CreateDbContext())
            {
                await db.Database.MigrateAsync();
                db.SimulationCheckpoints.Add(new SimulationCheckpoint { StateJson = json, Tick = state.Tick });
                db.RiskLocks.Add(new RiskLock { Reason = "Synthetic recovery lock" });
                await db.SaveChangesAsync();
            }
            for (var i = 0; i < 2; i++)
            {
                var engine = new RacPersistentEngine(factory, new RacSimulator(new RiskPolicy()),
                    NullLogger<RacPersistentEngine>.Instance);
                var snapshot = await engine.SnapshotAsync(CancellationToken.None);
                Assert.True(snapshot.RiskLocked);
                Assert.False(snapshot.Running);
                await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync(CancellationToken.None));
                await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ResetAsync(CancellationToken.None));
                Assert.True((await engine.SnapshotAsync(CancellationToken.None)).RiskLocked);
            }
            await using var check = factory.CreateDbContext();
            Assert.Equal(json, (await check.SimulationCheckpoints.SingleAsync()).StateJson);
            Assert.True((await check.RiskLocks.SingleAsync()).Active);
            Assert.Empty(await check.Orders.ToArrayAsync());
            Assert.Empty(await check.TestnetOrders.ToArrayAsync());
        }
        finally
        {
            await using var db = factory.CreateDbContext();
            await db.Database.EnsureDeletedAsync();
        }
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }
}
