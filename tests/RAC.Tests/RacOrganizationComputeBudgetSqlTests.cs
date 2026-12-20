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
            await recovered.Database.ExecuteSqlRawAsync("UPDATE [rac].[OrganizationComputeBudgets] SET [ApprovedUnits]=1 WHERE [Id]=1");
            Assert.True(await store.RegisterWithinPersistedBudgetAsync("virtual-budget-a","Budget A","AUDIT",100,1,default));
            Assert.False(await store.RegisterWithinPersistedBudgetAsync("virtual-budget-a","Budget A","AUDIT",100,1,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.RegisterWithinPersistedBudgetAsync("virtual-budget-b","Budget B","AUDIT",100,1,default));
            Assert.False(await recovered.OrganizationMembers.AnyAsync(x=>x.Id=="virtual-budget-b"));
            Assert.Equal(1L,await recovered.OrganizationComputeReservations.SumAsync(x=>x.Units));
            Assert.Empty(await recovered.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
