using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;
namespace RAC.Tests;
public sealed class RacOrganizationComputeReservationSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [Fact]
    public async Task ReservationConstraintsAndPersistence()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_COMPUTE_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        try
        {
            await using var db=new RacDbContext(options);
            await db.Database.MigrateAsync();
            db.OrganizationComputeReservations.Add(new RacOrganizationComputeReservation{MemberId="ana",Units=3,RecordedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            await using var recovered=new RacDbContext(options);
            Assert.Equal(3L,(await recovered.OrganizationComputeReservations.SingleAsync()).Units);
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>recovered.Database.ExecuteSqlRawAsync("UPDATE [rac].[OrganizationComputeReservations] SET [Units]=0"));
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>recovered.Database.ExecuteSqlRawAsync("INSERT INTO [rac].[OrganizationComputeReservations] ([MemberId],[Units],[RecordedUtc]) VALUES ('missing-agent',1,SYSDATETIMEOFFSET())"));
            var factory=new Factory(options);
            var provisioning=new RacOrganizationProvisioningStore(factory);
            Assert.True(await provisioning.RegisterAsync("virtual-compute-a","Compute A","AUDIT",default));
            Assert.True(await provisioning.RegisterAsync("virtual-compute-b","Compute B","AUDIT",default));
            var store=new RacOrganizationComputeReservationStore(factory);
            Assert.True(await store.ReserveAsync("virtual-compute-a",2,5,default));
            Assert.False(await store.ReserveAsync("virtual-compute-a",2,5,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ReserveAsync("virtual-compute-b",1,5,default));
            Assert.Equal(2,await recovered.OrganizationComputeReservations.CountAsync());
            Assert.Empty(await recovered.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
