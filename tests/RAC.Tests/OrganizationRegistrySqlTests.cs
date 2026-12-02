using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class OrganizationRegistrySqlTests
{
    [Fact]
    public async Task MigrationRegistersInitialTeamAndPreservesHistory()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        try
        {
            await using var db = new RacDbContext(options);
            await db.Database.MigrateAsync();
            await db.Database.MigrateAsync();
            var members = await db.OrganizationMembers.AsNoTracking().ToListAsync();
            Assert.Equal(21,members.Count);
            Assert.Equal(21,await db.OrganizationLifecycle.CountAsync());
            foreach(var initial in RacOrganization.All)
            {
                var member=Assert.Single(members,x=>x.Id==initial.Id);
                Assert.Equal(initial.Name,member.Name);
                Assert.Equal(initial.Role,member.Role);
                Assert.Equal(initial.ReportsTo,member.ReportsTo);
                Assert.Equal("REGISTERED",member.State);
                Assert.Equal(initial.Id is "ana" or "carlos",member.Essential);
                Assert.NotEmpty(member.Version);
            }
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>
                db.Database.ExecuteSqlRawAsync("DELETE FROM rac.OrganizationLifecycle"));
            Assert.Equal(21,await db.OrganizationLifecycle.CountAsync());
            Assert.Empty(await db.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
