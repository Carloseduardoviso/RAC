using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationDepartmentStoreSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    [Fact]
    public async Task DepartmentLifecyclePersistsAndProtectsOccupiedTeamsAndHierarchy()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_DEPARTMENT_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=factory.CreateDbContext();
            await db.GetService<IMigrator>().MigrateAsync("20261222182415_OrganizationDepartmentRegistry");
            var store=new RacOrganizationDepartmentStore(factory);
            Assert.True(await store.CreateAsync("research-a","Research A",["MARKET_DISCOVERY"],default));
            Assert.False(await store.CreateAsync("research-a","Research A",["MARKET_DISCOVERY"],default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.CreateAsync("research-a","Conflicting",["MARKET_DISCOVERY"],default));
            Assert.True(await store.CreateAsync("research-b","Research B",["MARKET_DISCOVERY","QUANTITATIVE_RESEARCH"],default));
            Assert.True(await store.CreateAsync("risk-a","Risk A",["AUDIT"],default));
            Assert.True(await store.CreateAsync("new-role-dept","New role",["FUTURE_COMPETENCY","PAPER_TRADING"],default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.AssignAsync("market-btc","new-role-dept",null,default));
            db.PaperAccounts.Add(new PaperAccount{Id=1,Running=false});
            db.PaperPositions.Add(new PaperPosition{Symbol="BTCUSDT",Quantity=1m,EntryPriceBrl=10m,LastPriceBrl=10m});
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.AssignAsync("market-btc","new-role-dept",null,default));
            Assert.True(await store.AssignAsync("daniel","research-a",null,default));
            Assert.False(await store.AssignAsync("daniel","research-a",null,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.AssignAsync("daniel","risk-a","research-a",default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.AssignAsync("ana","research-b",null,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.DeactivateAsync("research-a",default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.MergeAsync("research-b","research-a",default));
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",Description="TEST",Status="Pending",UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.AssignAsync("daniel","research-b","research-a",default));
            var task=await db.AgentTasks.SingleAsync();task.Status="Completed";await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.AssignAsync("daniel","research-b","risk-a",default));
            Assert.True(await store.AssignAsync("daniel","research-b","research-a",default));
            Assert.True(await store.MergeAsync("research-b","research-a",default));
            Assert.True(await store.DeactivateAsync("risk-a",default));
            var status=await new RacOrganizationDepartmentStore(factory).ReadAsync(default);
            Assert.False(status.RegistrationAuthorized);
            Assert.False(status.TradingAuthorized);
            Assert.False(Assert.Single(status.Departments,x=>x.Department.Id=="research-a").Department.Active);
            var active=Assert.Single(status.Departments,x=>x.Department.Id=="research-b");
            Assert.True(active.Department.Active);
            Assert.Equal(new[]{"MARKET_DISCOVERY","QUANTITATIVE_RESEARCH"},active.Department.Roles);
            Assert.Equal("daniel",Assert.Single(active.MemberIds));
            Assert.Contains("FUTURE_COMPETENCY",Assert.Single(status.Departments,x=>x.Department.Id=="new-role-dept").Department.Roles);
            Assert.Equal(21,await db.OrganizationMembers.CountAsync());
            var persisted=await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id=="daniel");
            Assert.Equal("rebeca",persisted.ReportsTo);
            Assert.Equal("REGISTERED",persisted.State);
            Assert.Equal(8,await db.OrganizationDepartmentEvents.CountAsync());
            var evt=await db.OrganizationDepartmentEvents.AsNoTracking().FirstAsync();
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM rac.OrganizationDepartmentEvents WHERE Id={evt.Id}"));
            var applied=(await db.Database.GetAppliedMigrationsAsync()).ToArray();
            Assert.EndsWith("_OrganizationDepartmentRegistry",applied[^1]);
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.GetService<IMigrator>().MigrateAsync(applied[^2]));
            Assert.Equal(8,await db.OrganizationDepartmentEvents.CountAsync());
            Assert.Empty(await db.TestnetOrders.ToListAsync());
            Assert.Empty(await db.Orders.ToListAsync());
        }
        finally
        {
            await using var cleanup=factory.CreateDbContext();
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
