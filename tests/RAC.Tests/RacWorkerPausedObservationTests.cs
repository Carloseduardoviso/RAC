using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api.Models;
using RAC.Api.Services;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacWorkerPausedObservationTests
{
    [Fact]
    public async Task Paused_worker_observation_counts_success_without_mutating_the_locked_checkpoint()
    {
        if (!OperatingSystem.IsWindows()) return;

        var name = "RAC_WORKER_PAUSED_TEST_" + Guid.NewGuid().ToString("N");
        const string master = @"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Pooling=False";
        var options = new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(master.Replace("Database=master", "Database=" + name)).Options;
        var factory = new Factory(options);
        var state = new RacSimulator(new RiskPolicy()).ExportState() with
        {
            Tick = 17, Running = false, RiskLocked = true,
            RiskMessage = "Synthetic worker observation lock", PendingEvents = []
        };
        var json = JsonSerializer.Serialize(state);

        try
        {
            await using (var db = factory.CreateDbContext())
            {
                await db.Database.MigrateAsync();
                db.SimulationCheckpoints.Add(new SimulationCheckpoint { StateJson = json, Tick = state.Tick });
                db.RiskLocks.Add(new RiskLock { Reason = "Synthetic worker observation lock" });
                await db.SaveChangesAsync();
            }
            var engine = new RacPersistentEngine(factory, new RacSimulator(new RiskPolicy()),
                NullLogger<RacPersistentEngine>.Instance);
            var baseline = await engine.SnapshotAsync(CancellationToken.None);
            Assert.False(baseline.Running);
            Assert.True(baseline.RiskLocked);
            Assert.False(baseline.RealOrdersEnabled);
            Assert.False(baseline.TestnetOrdersEnabled);
            var logger = new Recorder();
            using (var observations = new ObservationListener())
            using (var worker = new RacWorker(engine, logger))
            {
                await worker.StartAsync(CancellationToken.None);
                try
                {
                    var completed = await Task.WhenAny(observations.TwoTicks.Task, Task.Delay(TimeSpan.FromSeconds(12)));
                    Assert.Same(observations.TwoTicks.Task, completed);
                }
                finally { await worker.StopAsync(CancellationToken.None); }
                Assert.True(observations.Count >= 2);
                Assert.False(observations.HasTags);
                Assert.Equal(1, logger.MarkerCount);
            }

            // Cancellation before the first timer tick is not a success observation.
            using (var observations = new ObservationListener())
            {
                var cancelledLogger = new Recorder();
                using var cancelled = new RacWorker(engine, cancelledLogger);
                using var cts = new CancellationTokenSource();
                cts.Cancel();
                try { await cancelled.StartAsync(cts.Token); }
                catch (OperationCanceledException) { }
                await cancelled.StopAsync(CancellationToken.None);
                Assert.Equal(0, observations.Count);
                Assert.Equal(0, cancelledLogger.MarkerCount);
            }

            // A synthetic storage fault latches the real engine. Subsequent TickAsync
            // throws before any market action; neither counter nor success marker may fire.
            factory.FailCreate = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => engine.PauseAsync(CancellationToken.None));
            factory.FailCreate = false;
            using (var observations = new ObservationListener())
            {
                var failedLogger = new Recorder();
                using var failed = new RacWorker(engine, failedLogger);
                await failed.StartAsync(CancellationToken.None);
                try
                {
                    var completed = await Task.WhenAny(failedLogger.Critical.Task, Task.Delay(TimeSpan.FromSeconds(8)));
                    Assert.Same(failedLogger.Critical.Task, completed);
                }
                finally { await failed.StopAsync(CancellationToken.None); }
                Assert.Equal(0, observations.Count);
                Assert.Equal(0, failedLogger.MarkerCount);
            }

            await using var check = factory.CreateDbContext();
            var checkpoint = await check.SimulationCheckpoints.AsNoTracking().SingleAsync();
            Assert.Equal(17, checkpoint.Tick);
            Assert.Equal(json, checkpoint.StateJson);
            Assert.True((await check.RiskLocks.SingleAsync()).Active);
            Assert.Empty(await check.Orders.ToArrayAsync());
            Assert.Empty(await check.Positions.ToArrayAsync());
            Assert.Empty(await check.TestnetOrders.ToArrayAsync());
            Assert.Empty(await check.PaperFills.ToArrayAsync());
            Assert.Empty(await check.PaperPositions.ToArrayAsync());
        }
        finally
        {
            factory.FailCreate = false;
            await using (var cleanup = factory.CreateDbContext())
                await cleanup.Database.EnsureDeletedAsync();
            await using var sql = new SqlConnection(master);
            await sql.OpenAsync();
            await using var command = new SqlCommand("SELECT DB_ID(@name)", sql);
            command.Parameters.AddWithValue("@name", name);
            Assert.Equal(DBNull.Value, await command.ExecuteScalarAsync());
        }
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public bool FailCreate { get; set; }
        public RacDbContext CreateDbContext() => FailCreate
            ? throw new InvalidOperationException("Synthetic persistence failure")
            : new(options);
    }

    private sealed class Recorder : ILogger<RacWorker>
    {
        private int markerCount;
        public int MarkerCount => Volatile.Read(ref markerCount);
        public TaskCompletionSource<bool> Critical { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (level == LogLevel.Information && formatter(state, exception) == "RAC_WORKER_PAUSED_TICK_OK")
                Interlocked.Increment(ref markerCount);
            if (level == LogLevel.Critical) Critical.TrySetResult(true);
        }
    }

    private sealed class ObservationListener : IDisposable
    {
        private readonly MeterListener listener = new();
        private long count;
        private int hasTags;
        public long Count => Interlocked.Read(ref count);
        public bool HasTags => Volatile.Read(ref hasTags) != 0;
        public TaskCompletionSource<bool> TwoTicks { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ObservationListener()
        {
            listener.InstrumentPublished = (instrument, current) =>
            {
                if (instrument.Meter.Name == "RAC.Worker" && instrument.Name == "rac.worker.paused_ticks")
                    current.EnableMeasurementEvents(instrument);
            };
            listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
            {
                if (!tags.IsEmpty) Interlocked.Exchange(ref hasTags, 1);
                if (Interlocked.Add(ref count, measurement) >= 2) TwoTicks.TrySetResult(true);
            });
            listener.Start();
        }
        public void Dispose() => listener.Dispose();
    }
}