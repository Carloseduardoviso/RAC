using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationLeadershipDemandReaderSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    [Fact]
    public async Task LeadershipLoadUsesActualRegistryOutstandingTasksAndReservationsOnly()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_LEADERSHIP_DEMAND_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=factory.CreateDbContext();
            await db.Database.MigrateAsync();
            foreach(var state in new[]{"Pending","Running","Completed"})
                db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",
                    Description="MARKET_DISCOVERY",Status=state,UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            var provisioning=new RacOrganizationProvisioningStore(factory);
            Assert.True(await provisioning.RegisterWithReservationAsync("virtual-load-1","Load test","MARKET_DISCOVERY",50,2,10,default));
            var reader=new RacOrganizationLeadershipDemandReader(factory);
            var first=await reader.ReadAsync(2,1,default);
            Assert.False(first.TradingAuthorized);
            Assert.False(first.RegistrationAuthorized);
            Assert.Equal(3,first.Leaders.Count);
            var rebeca=Assert.Single(first.Leaders,x=>x.LeaderId=="rebeca");
            Assert.Equal(3,rebeca.AssignedMembers);
            Assert.Equal(2,rebeca.RegisteredMembers);
            Assert.Equal(1,rebeca.PendingHomologationMembers);
            Assert.Equal(2,rebeca.OutstandingTasks);
            Assert.Equal(2m,rebeca.ReservedComputeUnits);
            Assert.True(rebeca.DirectReportLimitExceeded);
            Assert.True(rebeca.TaskLimitExceeded);
            Assert.False(Assert.Single(first.Leaders,x=>x.LeaderId=="carlos").TaskLimitExceeded);
            var again=await new RacOrganizationLeadershipDemandReader(factory).ReadAsync(2,1,default);
            Assert.Equal(first.EvidenceSha256,again.EvidenceSha256);
            var wider=await reader.ReadAsync(5,3,default);
            Assert.False(Assert.Single(wider.Leaders,x=>x.LeaderId=="rebeca").TaskLimitExceeded);
            Assert.NotEqual(first.EvidenceSha256,wider.EvidenceSha256);
            Assert.Equal(22,await db.OrganizationMembers.CountAsync());
            Assert.Equal(3,await db.AgentTasks.CountAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
            Assert.False(await db.Orders.AnyAsync());
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(()=>reader.ReadAsync(0,1,default));
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="carlos",Specialist="daniel",
                Description="MARKET_DISCOVERY",Status="Pending",UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadAsync(2,1,default));
        }
        finally
        {
            await using var cleanup=factory.CreateDbContext();
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
