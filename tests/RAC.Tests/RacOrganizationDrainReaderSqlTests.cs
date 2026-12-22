using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;
public sealed class RacOrganizationDrainReaderSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    [Fact]
    public async Task ActualOutstandingTasksPositionsAndFoundersBlockDeactivation()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_DRAIN_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=factory.CreateDbContext();
            await db.Database.MigrateAsync();
            var reader=new RacOrganizationDrainReader(factory);
            Assert.Equal("ESSENTIAL_REVIEW_REQUIRED",(await reader.ReadAsync("carlos",default)).Decision.State);
            var task=new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",Description="DRAIN TEST",Status="Pending",UpdatedUtc=DateTimeOffset.UtcNow};
            db.AgentTasks.Add(task);
            await db.SaveChangesAsync();
            var pending=await reader.ReadAsync("daniel",default);
            Assert.Equal(1,pending.PendingTasks);
            Assert.Equal("DRAIN_REQUIRED",pending.Decision.State);
            task.Status="Completed";await db.SaveChangesAsync();
            var drained=await reader.ReadAsync("daniel",default);
            Assert.Equal("DEACTIVATION_REVIEW",drained.Decision.State);
            Assert.False(drained.DeactivationAuthorized);
            Assert.False(drained.Decision.TradingAuthorized);
            var noLedger=await reader.ReadAsync("market-btc",default);
            Assert.Equal("EVIDENCE_REQUIRED",noLedger.Decision.State);
            db.PaperAccounts.Add(new PaperAccount{Id=1,Running=false});
            db.PaperPositions.Add(new PaperPosition{Symbol="BTCUSDT",Quantity=1m,EntryPriceBrl=10m,LastPriceBrl=10m});
            await db.SaveChangesAsync();
            var held=await reader.ReadAsync("market-btc",default);
            Assert.Equal(1,held.OpenPositions);
            Assert.Equal("OPEN_POSITIONS",held.Decision.State);
            Assert.False(held.DeactivationAuthorized);
            Assert.False(held.TradingAuthorized);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadAsync("DANIEL",default));
            Assert.Equal("REGISTERED",(await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id=="daniel")).State);
            Assert.Equal(1,await db.PaperPositions.CountAsync());
            Assert.False(await db.Orders.AnyAsync());Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally{await using var cleanup=factory.CreateDbContext();await cleanup.Database.EnsureDeletedAsync();}
    }
}
