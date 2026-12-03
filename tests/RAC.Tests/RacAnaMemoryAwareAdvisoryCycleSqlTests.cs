using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacAnaMemoryAwareAdvisoryCycleSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }

    [Fact]
    public async Task MemoryPreflightIsIsolatedFailClosedAndRecoversAfterRecomposition()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ANA_MEMORY_CYCLE_"
            + Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory = new Factory(options);
        try
        {
            await using (var db = new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                db.AgentMessages.AddRange(
                    new RacAgentMessageRecord { Id=Guid.NewGuid(), CorrelationId=Guid.NewGuid(),
                        Sender="daniel", Recipient="ana", Kind="Report", Content="Synthetic private",
                        CreatedUtc=DateTimeOffset.UtcNow },
                    new RacAgentMessageRecord { Id=Guid.NewGuid(), CorrelationId=Guid.NewGuid(),
                        Sender="miguel", Recipient="carlos", Kind="Report", Content="Unrelated",
                        CreatedUtc=DateTimeOffset.UtcNow });
                db.AgentTasks.Add(new RacAgentTaskRecord {Id=Guid.NewGuid(),
                    Leader="ana", Specialist="daniel", Description="Synthetic",
                    Status="Pending", UpdatedUtc=DateTimeOffset.UtcNow});
                await db.SaveChangesAsync();
            }
            var observed = new List<(int Messages,int Tasks)>();
            var advisory = new RacAnaAdvisoryCycle(
                new RacAnaRecentReview(factory), new RacAnaAdvisoryStore(factory));
            var cycle = new RacAnaMemoryAwareAdvisoryCycle(advisory, factory,
                (messages,tasks)=>observed.Add((messages,tasks)));
            var now=DateTimeOffset.UtcNow;
            var age=TimeSpan.FromMinutes(5);

            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                ()=>cycle.RunAsync(now,age,default)); // REGISTERED by default.
            Assert.Empty(observed);
            await using(var check=new RacDbContext(options))
                Assert.Empty(await check.AnaAdvisories.ToListAsync());

            await using(var db=new RacDbContext(options))
            {
                var member=await db.OrganizationMembers.SingleAsync(x=>x.Id=="ana");
                member.State="ACTIVE"; // Disposable database only; never production.
                await db.SaveChangesAsync();
            }
            var first=await cycle.RunAsync(now,age,default);
            Assert.False(first.TradingAuthorized);
            Assert.Equal((1,1),Assert.Single(observed));
            await using(var check=new RacDbContext(options))
            {
                Assert.Single(await check.AnaAdvisories.ToListAsync());
                Assert.False(await check.TestnetOrders.AnyAsync());
                Assert.False(await check.Orders.AnyAsync());
            }

            await using(var db=new RacDbContext(options))
            {
                var member=await db.OrganizationMembers.SingleAsync(x=>x.Id=="ana");
                member.State="PAUSED";
                await db.SaveChangesAsync();
            }
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                ()=>cycle.RunAsync(now,age,default));
            Assert.Single(observed);
            await using(var check=new RacDbContext(options))
                Assert.Single(await check.AnaAdvisories.ToListAsync());

            await using(var db=new RacDbContext(options))
            {
                var member=await db.OrganizationMembers.SingleAsync(x=>x.Id=="ana");
                member.State="ACTIVE";
                member.Role="RESEARCH";
                await db.SaveChangesAsync();
            }
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                ()=>cycle.RunAsync(now,age,default));
            Assert.Single(observed);

            await using(var db=new RacDbContext(options))
            {
                var member=await db.OrganizationMembers.SingleAsync(x=>x.Id=="ana");
                member.Role="COORDINATION";
                await db.SaveChangesAsync();
            }
            // Recreate reader, advisory and wrapper as after an application restart.
            var recovered=new RacAnaMemoryAwareAdvisoryCycle(
                new RacAnaAdvisoryCycle(new RacAnaRecentReview(new Factory(options)),
                    new RacAnaAdvisoryStore(new Factory(options))),
                new Factory(options),
                (messages,tasks)=>observed.Add((messages,tasks)));
            var repeated=await recovered.RunAsync(now,age,default);
            Assert.Equal(first.Status,repeated.Status);
            Assert.Equal(new[] {(1,1),(1,1)}, observed);
            await using(var check=new RacDbContext(options))
            {
                Assert.Single(await check.AnaAdvisories.ToListAsync());
                Assert.Equal(2,await check.AgentMessages.CountAsync());
                Assert.Single(await check.AgentTasks.ToListAsync());
                Assert.False(await check.TestnetOrders.AnyAsync());
                Assert.False(await check.Orders.AnyAsync());
            }
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
