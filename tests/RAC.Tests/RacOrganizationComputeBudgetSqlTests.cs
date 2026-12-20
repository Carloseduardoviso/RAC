using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;
namespace RAC.Tests;
public sealed class RacOrganizationComputeBudgetSqlTests
{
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
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRawAsync("INSERT INTO [rac].[OrganizationComputeBudgets] ([Id],[ApprovedUnits],[RecordedUtc]) VALUES (2,1,SYSDATETIMEOFFSET())"));
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRawAsync("INSERT INTO [rac].[OrganizationComputeBudgets] ([Id],[ApprovedUnits],[RecordedUtc]) VALUES (1,-1,SYSDATETIMEOFFSET())"));
            db.OrganizationComputeBudgets.Add(new RacOrganizationComputeBudget{Id=1,ApprovedUnits=0,RecordedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            await using var recovered=new RacDbContext(options);
            Assert.Equal(0L,(await recovered.OrganizationComputeBudgets.SingleAsync()).ApprovedUnits);
            Assert.Empty(await recovered.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
