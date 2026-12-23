using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Data.SqlClient;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacLocalChecklistQueueSqlTests
{
    private const string PreviousMigration = "20261223143414_BrainLessonReferenceNomination";
    private const string JobMigration = "20261223150000_LocalChecklistJob";
    private static readonly string Key = new('A', 64);
    private static readonly string Request = new('B', 64);
    private static readonly string Receipt = new('C', 64);
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }

    private static DbContextOptions<RacDbContext> Options() => new DbContextOptionsBuilder<RacDbContext>()
        .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_LOCAL_CHECKLIST_TEST_" +
            Guid.NewGuid().ToString("N") + ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True")
        .Options;

    private static async Task WithDb(Func<RacDbContext, Factory, Clock, Task> test, bool migrate = true)
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = Options();
        await using var db = new RacDbContext(options);
        try
        {
            if (migrate) await db.Database.MigrateAsync();
            await test(db, new Factory(options), new Clock());
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public Task ConcurrentEnqueueAndClaimsAreUniqueAndExactReplayPreservesLease() => WithDb(async (db, factory, clock) =>
    {
        var queue = new RacLocalChecklistQueue(factory, clock);
        var created = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            new RacLocalChecklistQueue(factory, clock).EnqueueAsync(Key, Request, default)));
        Assert.All(created, x => Assert.Equal(Key, x.KeySha256));
        Assert.Single(created.Where(x => x.Created));
        Assert.Equal(1, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM dbo.RacLocalChecklistJob").SingleAsync());
        var claims = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            new RacLocalChecklistQueue(factory, clock).ClaimAsync(Key, default)));
        var claimed = Assert.Single(claims.Where(x => x is not null))!;
        Assert.NotEqual(Guid.Empty, claimed.LeaseId);
        Assert.Equal(1, claimed.Attempts);
        Assert.False(claimed.ExecutionAuthorized);
        Assert.False(claimed.TradingAuthorized);
        var replay = await queue.EnqueueAsync(Key, Request, default);
        Assert.False(replay.Created);
        Assert.Equal(RacTaskStatus.Running, replay.Status);
        Assert.Null(await queue.ClaimAsync(Key, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.EnqueueAsync(Key, Receipt, default));
        Assert.False(await db.AgentTasks.AnyAsync());
        Assert.False(await db.AgentMessages.AnyAsync());
        Assert.False(await db.TestnetOrders.AnyAsync());
    });

    [Fact]
    public Task RecoveryAndCompletionAreFencedAndIdempotentAfterRestart() => WithDb(async (db, factory, clock) =>
    {
        var queue = new RacLocalChecklistQueue(factory, clock);
        await queue.EnqueueAsync(Key, Request, default);
        var first = (await queue.ClaimAsync(Key, default))!;
        Assert.False(await queue.RenewAsync(Key, Guid.NewGuid(), default));
        Assert.Equal(0, await queue.RecoverExpiredAsync(default));
        clock.Now = clock.Now.AddMinutes(5);
        Assert.False(await queue.RenewAsync(Key, first.LeaseId, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.CompleteAsync(Key, first.LeaseId, Receipt, default));
        Assert.Equal(1, await queue.RecoverExpiredAsync(default));
        var restarted = new RacLocalChecklistQueue(factory, clock);
        var second = (await restarted.ClaimAsync(Key, default))!;
        Assert.Equal(2, second.Attempts);
        Assert.NotEqual(first.LeaseId, second.LeaseId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => restarted.CompleteAsync(Key, first.LeaseId, Receipt, default));
        var result = await restarted.CompleteAsync(Key, second.LeaseId, Receipt, default);
        Assert.Equal(RacTaskStatus.Completed, result.Status);
        Assert.Equal(Receipt, result.ReceiptSha256);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.TradingAuthorized);
        var exactReplay = await new RacLocalChecklistQueue(factory, clock)
            .CompleteAsync(Key, second.LeaseId, Receipt, default);
        Assert.Equal(result, exactReplay);
        await Assert.ThrowsAsync<InvalidOperationException>(() => restarted.CompleteAsync(Key, second.LeaseId, Request, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => restarted.CompleteAsync(Key, first.LeaseId, Receipt, default));
        Assert.Null(await restarted.ClaimAsync(Key, default));
        Assert.Equal(0, await restarted.RecoverExpiredAsync(default));
        Assert.False(await db.AgentMessages.AnyAsync());
        Assert.False(await db.TestnetOrders.AnyAsync());
    });

    [Fact]
    public Task ThreeExpiredAttemptsBecomeTerminalWithoutReceipt() => WithDb(async (db, factory, clock) =>
    {
        var queue = new RacLocalChecklistQueue(factory, clock);
        await queue.EnqueueAsync(Key, Request, default);
        for (int attempt=1; attempt<=RacTaskLifecycle.MaxAttempts; attempt++)
        {
            var claim = (await queue.ClaimAsync(Key, default))!;
            Assert.Equal(attempt, claim.Attempts);
            clock.Now = clock.Now.AddMinutes(4);
            Assert.True(await queue.RenewAsync(Key, claim.LeaseId, default));
            clock.Now = clock.Now.AddMinutes(1);
            Assert.Equal(0, await queue.RecoverExpiredAsync(default));
            clock.Now = clock.Now.AddMinutes(4);
            Assert.Equal(1, await queue.RecoverExpiredAsync(default));
        }
        var replay = await queue.EnqueueAsync(Key, Request, default);
        Assert.Equal(RacTaskStatus.Failed, replay.Status);
        Assert.False(replay.Created);
        Assert.Null(await queue.ClaimAsync(Key, default));
        Assert.Equal(0, await queue.RecoverExpiredAsync(default));
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM dbo.RacLocalChecklistJob WHERE ReceiptSha256 IS NOT NULL").SingleAsync());
    });

    [Fact]
    public Task QueueRecoveryDoesNotTouchExistingSpecialistTasks() => WithDb(async (db, factory, clock) =>
    {
        var tasks = new RacAgentTaskStore(factory);
        var ordinary = await tasks.EnqueueAsync("rebeca", "daniel", "Synthetic ordinary task", default);
        var old = (await tasks.ClaimAsync("daniel", default))!;
        var queue = new RacLocalChecklistQueue(factory, clock);
        await queue.EnqueueAsync(Key, Request, default);
        Assert.NotNull(await queue.ClaimAsync(Key, default));
        clock.Now = clock.Now.AddMinutes(5);
        Assert.Equal(1, await queue.RecoverExpiredAsync(default));
        Assert.Null(await tasks.ClaimAsync("daniel", default));
        var actual = await db.AgentTasks.AsNoTracking().SingleAsync();
        Assert.Equal(ordinary.Id, actual.Id);
        Assert.Equal("Running", actual.Status);
        Assert.Equal(old.LeaseId, actual.LeaseId);
        Assert.Equal(1, actual.Attempts);
    });

    [Fact]
    public Task InvalidDigestsAndUnknownJobFailClosed() => WithDb(async (db, factory, clock) =>
    {
        var queue = new RacLocalChecklistQueue(factory, clock);
        foreach(var invalid in new[] { "", Key.ToLowerInvariant(), Key+" ", new string('G',64), new string('A',63) })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => queue.EnqueueAsync(invalid, Request, default));
            await Assert.ThrowsAsync<ArgumentException>(() => queue.EnqueueAsync(Key, invalid, default));
        }
        Assert.Null(await queue.ClaimAsync(Key, default));
        Assert.False(await queue.RenewAsync(Key, Guid.NewGuid(), default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.CompleteAsync(Key, Guid.NewGuid(), Receipt, default));
        await queue.EnqueueAsync(Key, Request, default);
        var claim = (await queue.ClaimAsync(Key, default))!;
        await Assert.ThrowsAsync<ArgumentException>(() => queue.CompleteAsync(Key, claim.LeaseId, "raw model response", default));
        Assert.False(await queue.RenewAsync(Key, Guid.Empty, default));
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM dbo.RacLocalChecklistJob WHERE ReceiptSha256 IS NOT NULL").SingleAsync());
    });

    [Fact]
    public Task CapacityBoundRejectsNewRequestsButAllowsExactReplay() => WithDb(async (db, factory, clock) =>
    {
        var queue = new RacLocalChecklistQueue(factory, clock);
        for(int i=0;i<RacLocalChecklistQueue.MaxActiveJobs;i++)
            Assert.True((await queue.EnqueueAsync(i.ToString("X64"), Request, default)).Created);
        Assert.False((await queue.EnqueueAsync(0.ToString("X64"), Request, default)).Created);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.EnqueueAsync(Key, Request, default));
        var first = (await queue.ClaimAsync(0.ToString("X64"), default))!;
        await queue.CompleteAsync(0.ToString("X64"), first.LeaseId, Receipt, default);
        Assert.True((await queue.EnqueueAsync(Key, Request, default)).Created);
    });

    [Fact]
    public Task AdditiveMigrationRollsBackOnlyWhenEmpty() => WithDb(async (db, factory, clock) =>
    {
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);
        Assert.DoesNotContain(JobMigration, await db.Database.GetAppliedMigrationsAsync());
        await migrator.MigrateAsync(JobMigration);
        Assert.Contains(JobMigration, await db.Database.GetAppliedMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges());
        await migrator.MigrateAsync(PreviousMigration);
        Assert.DoesNotContain(JobMigration, await db.Database.GetAppliedMigrationsAsync());
        await migrator.MigrateAsync(JobMigration);
        var queue = new RacLocalChecklistQueue(factory, clock);
        var created = await queue.EnqueueAsync(Key, Request, default);
        Assert.True(created.Created);
        await Assert.ThrowsAsync<SqlException>(() => migrator.MigrateAsync(PreviousMigration));
        Assert.Contains(JobMigration, await db.Database.GetAppliedMigrationsAsync());
        Assert.False((await queue.EnqueueAsync(Key, Request, default)).Created);
    }, migrate: false);
}
