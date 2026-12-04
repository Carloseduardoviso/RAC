using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;
namespace RAC.Tests;

public sealed class RacSpecialistDispatcherSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task DispatchIsIdempotentAndDoesNotAccumulatePendingWork()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_DISPATCH_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options)) await db.Database.MigrateAsync();
            var dispatcher=new RacSpecialistDispatcher(new Factory(options));
            var now=DateTimeOffset.UtcNow;
            Assert.Equal(6,await dispatcher.DispatchAsync(now,default));
            Assert.Equal(0,await dispatcher.DispatchAsync(now,default));
            Assert.Equal(0,await dispatcher.DispatchAsync(now.AddHours(1),default));
            await using var check=new RacDbContext(options);
            Assert.Equal(6,await check.AgentTasks.CountAsync());
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
    [Fact]
    public async Task InterruptedTaskCanBeReclaimedAndOldLeaseCannotFinish()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_LEASE_RECOVERY_TEST_" + Guid.NewGuid().ToString("N") +
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using (var db = new RacDbContext(options)) await db.Database.MigrateAsync();
            var store = new RacAgentTaskStore(new Factory(options));
            var task = await store.EnqueueAsync("rebeca", "daniel", "MARKET_DISCOVERY", default);
            var first = Assert.IsType<RAC.Application.RacAgentTask>(await store.ClaimAsync("daniel", default));
            Assert.Equal(task.Id, first.Id);
            Assert.Null(await store.ClaimAsync("daniel", default));
            Assert.Equal(0, await store.RecoverExpiredAsync(default));
            await using (var db = new RacDbContext(options))
            {
                var row = await db.AgentTasks.SingleAsync(x => x.Id == task.Id);
                row.LeaseUntilUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
                await db.SaveChangesAsync();
            }
            Assert.Equal(1, await store.RecoverExpiredAsync(default));
            Assert.Equal(0, await store.RecoverExpiredAsync(default));
            var second = Assert.IsType<RAC.Application.RacAgentTask>(await store.ClaimAsync("daniel", default));
            Assert.Equal(first.Id, second.Id);
            Assert.Equal(2, second.Attempts);
            Assert.NotEqual(first.LeaseId, second.LeaseId);
            Assert.False(await store.RenewAsync(task.Id, "daniel", first.LeaseId!.Value, default));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                store.FinishAsync(task.Id, "daniel", first.LeaseId.Value, true, default));
            var completed = await store.FinishAsync(task.Id, "daniel", second.LeaseId!.Value, true, default);
            Assert.Equal(RAC.Application.RacTaskStatus.Completed, completed.Status);
            Assert.Null(await store.ClaimAsync("daniel", default));
            await using var check = new RacDbContext(options);
            Assert.Equal(1, await check.AgentTasks.CountAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db = new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task ExpiredThirdAttemptBecomesTerminalWithoutRequeue()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_LEASE_LIMIT_TEST_" + Guid.NewGuid().ToString("N") +
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using (var db = new RacDbContext(options)) await db.Database.MigrateAsync();
            var store = new RacAgentTaskStore(new Factory(options));
            var task = await store.EnqueueAsync("rebeca", "daniel", "MARKET_DISCOVERY", default);
            for (var attempt = 1; attempt <= RAC.Application.RacTaskLifecycle.MaxAttempts; attempt++)
            {
                var claimed = Assert.IsType<RAC.Application.RacAgentTask>(await store.ClaimAsync("daniel", default));
                Assert.Equal(task.Id, claimed.Id);
                Assert.Equal(attempt, claimed.Attempts);
                await using (var db = new RacDbContext(options))
                {
                    var row = await db.AgentTasks.SingleAsync(x => x.Id == task.Id);
                    row.LeaseUntilUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
                    await db.SaveChangesAsync();
                }
                Assert.Equal(1, await store.RecoverExpiredAsync(default));
                Assert.Equal(0, await store.RecoverExpiredAsync(default));
            }
            Assert.Null(await store.ClaimAsync("daniel", default));
            await using var check = new RacDbContext(options);
            var terminal = await check.AgentTasks.SingleAsync();
            Assert.Equal("Failed", terminal.Status);
            Assert.Equal(3, terminal.Attempts);
            Assert.Null(terminal.LeaseId);
            Assert.Null(terminal.LeaseUntilUtc);
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db = new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task RecoveryIsolatesExpiredTasksFromActiveSpecialists()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_LEASE_ISOLATION_TEST_" + Guid.NewGuid().ToString("N") +
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using (var db = new RacDbContext(options)) await db.Database.MigrateAsync();
            var store = new RacAgentTaskStore(new Factory(options));
            var members = RAC.Application.RacOrganization.Specialists.ToArray();
            Assert.Equal(6, members.Length);
            var dispatcher = new RacSpecialistDispatcher(new Factory(options));
            Assert.Equal(6, await dispatcher.DispatchAsync(DateTimeOffset.UtcNow, default));
            var claims = new List<RAC.Application.RacAgentTask>();
            foreach (var member in members)
                claims.Add(Assert.IsType<RAC.Application.RacAgentTask>(await store.ClaimAsync(member.Id, default)));
            var expired = claims.Take(3).ToArray();
            var active = claims.Skip(3).ToArray();
            await using (var db = new RacDbContext(options))
            {
                foreach (var claim in expired)
                {
                    var row = await db.AgentTasks.SingleAsync(x => x.Id == claim.Id);
                    row.LeaseUntilUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
                }
                await db.SaveChangesAsync();
            }
            Assert.Equal(3, await store.RecoverExpiredAsync(default));
            Assert.Equal(0, await store.RecoverExpiredAsync(default));
            foreach (var claim in active)
            {
                Assert.Null(await store.ClaimAsync(claim.Specialist, default));
                Assert.True(await store.RenewAsync(claim.Id, claim.Specialist, claim.LeaseId!.Value, default));
                await store.FinishAsync(claim.Id, claim.Specialist, claim.LeaseId.Value, true, default);
            }
            foreach (var claim in expired)
            {
                var next = Assert.IsType<RAC.Application.RacAgentTask>(await store.ClaimAsync(claim.Specialist, default));
                Assert.Equal(claim.Id, next.Id);
                Assert.Equal(2, next.Attempts);
                Assert.NotEqual(claim.LeaseId, next.LeaseId);
                Assert.False(await store.RenewAsync(claim.Id, claim.Specialist, claim.LeaseId!.Value, default));
                await store.FinishAsync(next.Id, next.Specialist, next.LeaseId!.Value, true, default);
            }
            await using var check = new RacDbContext(options);
            Assert.Equal(6, await check.AgentTasks.CountAsync());
            Assert.Equal(6, await check.AgentTasks.CountAsync(x => x.Status == "Completed"));
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db = new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }

}
