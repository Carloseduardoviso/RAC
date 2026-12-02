using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationDemandReaderSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [Fact]
    public async Task ReadsOutstandingTasksAndSubtractsPendingProposals()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_DEMAND_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=new RacDbContext(options);
            await db.Database.MigrateAsync();
            foreach(var state in new[]{"Pending","Running","Completed"})
                db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",Description="MARKET_DISCOVERY",Status=state,UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            var reader=new RacOrganizationDemandReader(factory);
            var gap=Assert.Single(await reader.ReadAsync(1,default));
            Assert.Equal("MARKET_DISCOVERY",gap.Role);
            Assert.Equal(2L,gap.PendingTasks);
            Assert.Equal(1L,gap.MissingAgents);
            Assert.Empty(await reader.ReadAsync(2,default));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(()=>reader.ReadAsync(0,default));
            var store=new RacOrganizationProvisioningStore(factory);
            Assert.True(await store.RegisterAsync("virtual-discovery-1","Discovery 1","MARKET_DISCOVERY",default));
            Assert.Empty(await reader.ReadAsync(1,default));
            Assert.Equal(3,await db.AgentTasks.CountAsync());
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="carlos",Specialist="daniel",Description="MARKET_DISCOVERY",Status="Pending",UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadAsync(1,default));
            Assert.Empty(await db.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}