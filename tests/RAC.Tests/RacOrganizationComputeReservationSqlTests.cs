using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;
namespace RAC.Tests;
public sealed class RacOrganizationComputeReservationSqlTests
{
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
            Assert.Empty(await recovered.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
