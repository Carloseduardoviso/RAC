using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacIntegratedWorkflowSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task ResearchAndRiskReportsReachCoordinationWithoutOrders()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_WORKFLOW_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options)) await db.Database.MigrateAsync();
            var factory=new Factory(options);
            var tasks=new RacAgentTaskStore(factory);
            var messages=new RacAgentMessageStore(factory);
            foreach(var (leader,specialist) in new[]{("rebeca","daniel"),("carlos","rafael")})
            {
                var task=await tasks.EnqueueAsync(leader,specialist,"Synthetic workflow",default);
                var claimed=await tasks.ClaimAsync(specialist,default);
                Assert.NotNull(claimed);
                Assert.Equal(task.Id,claimed.Id);
                var report=RacAgentCommunication.Create(specialist,leader,RacMessageKind.Report,
                    "Synthetic specialist report",task.Id,DateTimeOffset.UtcNow);
                await tasks.CompleteWithReportAsync(task.Id,specialist,claimed.LeaseId!.Value,report,default);
                Assert.Equal(report.Id,Assert.Single(await messages.ReadInboxAsync(leader,task.Id,10,default)).Id);
                Assert.Empty(await messages.ReadInboxAsync("ana",task.Id,10,default));
                var summary=RacAgentCommunication.Create(leader,"ana",RacMessageKind.Report,
                    "Synthetic leader summary",task.Id,DateTimeOffset.UtcNow);
                Assert.True(await messages.SaveAsync(summary,default));
                Assert.False(await messages.SaveAsync(summary,default));
                var recovered=new RacAgentMessageStore(new Factory(options));
                Assert.Equal(summary.Id,Assert.Single(await recovered.ReadInboxAsync("ana",task.Id,10,default)).Id);
                Assert.Empty(await recovered.ReadInboxAsync(specialist,task.Id,10,default));
            }
            await using var verify=new RacDbContext(options);
            Assert.Equal(2,await verify.AgentTasks.CountAsync(x=>x.Status=="Completed"));
            Assert.Equal(4,await verify.AgentMessages.CountAsync());
            Assert.False(await verify.Orders.AnyAsync());
            Assert.False(await verify.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
