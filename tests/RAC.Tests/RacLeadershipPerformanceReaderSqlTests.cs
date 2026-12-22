using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacLeadershipPerformanceReaderSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task TaskEvidenceDistinguishesCompletedReportedFailedAndUnreviewed()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_LEADER_PERFORMANCE_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=factory.CreateDbContext();
            await db.Database.MigrateAsync();
            var end=DateTimeOffset.UtcNow.AddMinutes(-1);
            var start=end.AddDays(-1);
            var completed=Guid.NewGuid();
            RacAgentTaskRecord TaskRow(Guid id,string leader,string specialist,string state,DateTimeOffset at)=>new()
            {
                Id=id,Leader=leader,Specialist=specialist,Description="MARKET_DISCOVERY",Status=state,UpdatedUtc=at
            };
            db.AgentTasks.AddRange(
                TaskRow(completed,"rebeca","daniel","Completed",start.AddHours(1)),
                TaskRow(Guid.NewGuid(),"rebeca","gabriel","Completed",start.AddHours(2)),
                TaskRow(Guid.NewGuid(),"rebeca","daniel","Failed",start.AddHours(3)),
                TaskRow(Guid.NewGuid(),"rebeca","gabriel","Running",start.AddHours(4)),
                TaskRow(Guid.NewGuid(),"rebeca","daniel","Pending",start.AddHours(5)),
                TaskRow(Guid.NewGuid(),"rebeca","daniel","Completed",start.AddDays(-1)),
                TaskRow(Guid.NewGuid(),"carlos","rafael","Completed",start.AddHours(6)));
            db.AgentMessages.Add(new RacAgentMessageRecord{Id=Guid.NewGuid(),CorrelationId=completed,Sender="daniel",
                Recipient="rebeca",Kind="Report",Content="Reported, not approved",CreatedUtc=start.AddHours(1)});
            await db.SaveChangesAsync();
            var reader=new RacLeadershipPerformanceReader(factory);
            var first=await reader.ReadTaskEvidenceAsync("rebeca",start,end,default);
            Assert.Equal(5,first.TaskCount);
            Assert.Equal(2,first.Completed);
            Assert.Equal(1,first.CompletedWithReport);
            Assert.Equal(1,first.Failed);
            Assert.Equal(2,first.Open);
            Assert.Null(first.AcceptedDeliveries);
            Assert.Null(first.ActualComputeCost);
            Assert.False(first.TradingAuthorized);
            Assert.False(first.PromotionAuthorized);
            Assert.Equal(first.EvidenceSha256,(await reader.ReadTaskEvidenceAsync("rebeca",start,end,default)).EvidenceSha256);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadTaskEvidenceAsync("daniel",start,end,default));
            db.AgentTasks.Add(TaskRow(Guid.NewGuid(),"rebeca","daniel","Failed",start.AddHours(7)));
            await db.SaveChangesAsync();
            Assert.NotEqual(first.EvidenceSha256,(await reader.ReadTaskEvidenceAsync("rebeca",start,end,default)).EvidenceSha256);
            db.AgentTasks.Add(TaskRow(Guid.NewGuid(),"rebeca","rafael","Completed",start.AddHours(8)));
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadTaskEvidenceAsync("rebeca",start,end,default));
            Assert.False(await db.Orders.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var cleanup=factory.CreateDbContext();
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
