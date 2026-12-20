using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;
namespace RAC.Tests;
public sealed class RacOrganizationComputeBudgetSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }
    [Fact]
    public async Task BudgetStartsUnconfiguredAndEnforcesSingleton()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_BUDGET_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        try
        {
            await using var db=new RacDbContext(options);
            await db.Database.MigrateAsync();
            Assert.Empty(await db.OrganizationComputeBudgets.ToListAsync());
            var store=new RacOrganizationProvisioningStore(new Factory(options));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.RegisterWithinPersistedBudgetAsync("virtual-budget-a","Budget A","AUDIT",100,1,default));
            Assert.False(await db.OrganizationMembers.AnyAsync(x=>x.Id=="virtual-budget-a"));
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRawAsync("INSERT INTO [rac].[OrganizationComputeBudgets] ([Id],[ApprovedUnits],[RecordedUtc]) VALUES (2,1,SYSDATETIMEOFFSET())"));
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRawAsync("INSERT INTO [rac].[OrganizationComputeBudgets] ([Id],[ApprovedUnits],[RecordedUtc]) VALUES (1,-1,SYSDATETIMEOFFSET())"));
            db.OrganizationComputeBudgets.Add(new RacOrganizationComputeBudget{Id=1,ApprovedUnits=0,RecordedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            await using var recovered=new RacDbContext(options);
            Assert.Equal(0L,(await recovered.OrganizationComputeBudgets.SingleAsync()).ApprovedUnits);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.RegisterWithinPersistedBudgetAsync("virtual-budget-a","Budget A","AUDIT",100,1,default));
            var ownerId=Guid.NewGuid();
            var budgets=new RacOrganizationComputeBudgetStore(new Factory(options));
            Assert.Equal(0L,await budgets.ReadAsync(default));
            Assert.True(await budgets.SetAsync(1,0,ownerId,default));
            Assert.False(await budgets.SetAsync(1,1,ownerId,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>budgets.SetAsync(2,0,ownerId,default));
            Assert.Equal(1L,await budgets.ReadAsync(default));
            Assert.True(await store.RegisterWithinPersistedBudgetAsync("virtual-budget-a","Budget A","AUDIT",100,1,default));
            Assert.False(await store.RegisterWithinPersistedBudgetAsync("virtual-budget-a","Budget A","AUDIT",100,1,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.RegisterWithinPersistedBudgetAsync("virtual-budget-b","Budget B","AUDIT",100,1,default));
            Assert.False(await recovered.OrganizationMembers.AnyAsync(x=>x.Id=="virtual-budget-b"));
            Assert.Equal(1L,await recovered.OrganizationComputeReservations.SumAsync(x=>x.Units));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>budgets.SetAsync(0,1,ownerId,default));
            async Task<bool> Change(int units)
            {
                try { return await new RacOrganizationComputeBudgetStore(new Factory(options)).SetAsync(units,1,ownerId,default); }
                catch(InvalidOperationException ex) when(ex.Message=="Compute budget changed.") { return false; }
            }
            Assert.Single(await Task.WhenAll(Enumerable.Range(2,8).Select(Change)),x=>x);
            Assert.InRange((await budgets.ReadAsync(default))!.Value,2L,9L);
            var changes=await recovered.OrganizationComputeBudgetChanges.AsNoTracking().ToListAsync();
            Assert.Equal(2,changes.Count);
            Assert.All(changes,x=>Assert.Equal(ownerId,x.OwnerId));
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>recovered.Database.ExecuteSqlRawAsync("DELETE FROM [rac].[OrganizationComputeBudgetChanges]"));
            Assert.Empty(await recovered.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
