using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacSpecialistDispatchFailureTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public RacDbContext CreateDbContext()
        {
            if(Interlocked.Increment(ref calls)==1) throw new InvalidOperationException("Synthetic transient database failure");
            return new(options);
        }
    }
    [Fact]
    public async Task WorkerContinuesAfterTransientDatabaseFailure()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_WORKER_FAILURE_TEST_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options)) await db.Database.MigrateAsync();
            var factory=new Factory(options);
            using var worker=new RacSpecialistDispatchWorker(new RacSpecialistDispatcher(factory,"daniel"),new RacAgentTaskStore(factory),NullLogger<RacSpecialistDispatchWorker>.Instance);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await worker.StartAsync(timeout.Token);
            try
            {
                while(true)
                {
                    await using var db=new RacDbContext(options);
                    if(await db.AgentTasks.AnyAsync(timeout.Token)) break;
                    await Task.Delay(200,timeout.Token);
                }
            }
            finally { await worker.StopAsync(CancellationToken.None); }
            Assert.True(factory.Calls>=3);
            await using var check=new RacDbContext(options);
            var task=await check.AgentTasks.SingleAsync();
            Assert.Equal("daniel",task.Specialist);
            Assert.Equal("Pending",task.Status);
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally { await using var db=new RacDbContext(options); await db.Database.EnsureDeletedAsync(); }
    }
}
