using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacSpecialistDispatchWorkerTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }
    [Fact]
    public async Task WorkerRecoversBacklogAutomaticallyAcrossCycles()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_WORKER_TEST_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options)) await db.Database.MigrateAsync();
            var factory=new Factory(options);
            var store=new RacAgentTaskStore(factory);
            var ids=new HashSet<Guid>();
            for(int i=0;i<105;i++)
            {
                var task=await store.EnqueueAsync("rebeca","daniel","Synthetic worker backlog "+i,default);
                ids.Add(task.Id);
                Assert.NotNull(await store.ClaimAsync("daniel",default));
            }
            await using(var db=new RacDbContext(options))
            {
                foreach(var row in await db.AgentTasks.ToListAsync()) row.LeaseUntilUtc=DateTimeOffset.UtcNow.AddMinutes(-1);
                await db.SaveChangesAsync();
            }
            using var worker=new RacSpecialistDispatchWorker(new RacSpecialistDispatcher(factory,"daniel"),store,NullLogger<RacSpecialistDispatchWorker>.Instance);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await worker.StartAsync(timeout.Token);
            try
            {
                while(true)
                {
                    await using var db=new RacDbContext(options);
                    if(await db.AgentTasks.CountAsync(x=>x.Status=="Pending",timeout.Token)==105) break;
                    await Task.Delay(200,timeout.Token);
                }
            }
            finally { await worker.StopAsync(CancellationToken.None); }
            await using var check=new RacDbContext(options);
            var rows=await check.AgentTasks.ToListAsync();
            Assert.Equal(105,rows.Count);
            Assert.True(ids.SetEquals(rows.Select(x=>x.Id)));
            Assert.All(rows,x=> { Assert.Equal("Pending",x.Status); Assert.Null(x.LeaseId); Assert.Equal(1,x.Attempts); });
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally { await using var db=new RacDbContext(options); await db.Database.EnsureDeletedAsync(); }
    }
}
