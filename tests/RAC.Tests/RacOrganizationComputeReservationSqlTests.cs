using Microsoft.EntityFrameworkCore.Infrastructure;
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
            async Task<bool> Attempt(int index)
            {
                var id="virtual-compute-race-"+index;
                await provisioning.RegisterAsync(id,"Compute race "+index,"AUDIT",default);
                try { return await new RacOrganizationComputeReservationStore(factory).ReserveAsync(id,1,6,default); }
                catch(InvalidOperationException ex) when(ex.Message=="Compute ceiling exhausted.") { return false; }
            }
            var results=await Task.WhenAll(Enumerable.Range(0,8).Select(Attempt));
            Assert.Single(results,x=>x);
            Assert.Equal(3,await recovered.OrganizationComputeReservations.CountAsync());
            Assert.Equal(6L,await recovered.OrganizationComputeReservations.SumAsync(x=>x.Units));
            Assert.True(await provisioning.RegisterWithReservationAsync("virtual-atomic","Atomic","AUDIT",100,2,8,default));
            Assert.False(await provisioning.RegisterWithReservationAsync("virtual-atomic","Atomic","AUDIT",100,2,8,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>provisioning.RegisterWithReservationAsync("virtual-atomic-rejected","Rejected","AUDIT",100,1,8,default));
            Assert.False(await recovered.OrganizationMembers.AnyAsync(x=>x.Id=="virtual-atomic-rejected"));
            Assert.False(await recovered.OrganizationLifecycle.AnyAsync(x=>x.MemberId=="virtual-atomic-rejected"));
            Assert.Equal(8L,await recovered.OrganizationComputeReservations.SumAsync(x=>x.Units));
            async Task<bool> AtomicAttempt(int index)
            {
                try { return await new RacOrganizationProvisioningStore(factory).RegisterWithReservationAsync("virtual-atomic-race-"+index,"Atomic race "+index,"AUDIT",100,1,9,default); }
                catch(InvalidOperationException ex) when(ex.Message=="Compute ceiling exhausted.") { return false; }
            }
            var atomicResults=await Task.WhenAll(Enumerable.Range(0,8).Select(AtomicAttempt));
            Assert.Single(atomicResults,x=>x);
            Assert.Equal(1,await recovered.OrganizationMembers.CountAsync(x=>x.Id.StartsWith("virtual-atomic-race-")));
            Assert.Equal(1,await recovered.OrganizationLifecycle.CountAsync(x=>x.MemberId.StartsWith("virtual-atomic-race-")));
            Assert.Equal(9L,await recovered.OrganizationComputeReservations.SumAsync(x=>x.Units));
            await using var restarted=new RacDbContext(options);
            Assert.Equal(9L,await restarted.OrganizationComputeReservations.SumAsync(x=>x.Units));
            Assert.Equal(9m,await new RacOrganizationComputeReservationStore(new Factory(options)).ReadReservedUnitsAsync(default));
            var restartedStore=new RacOrganizationProvisioningStore(new Factory(options));
            Assert.False(await restartedStore.RegisterWithReservationAsync("virtual-atomic","Atomic","AUDIT",100,2,9,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>restartedStore.RegisterWithReservationAsync("virtual-atomic","Atomic","AUDIT",100,3,9,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>restartedStore.RegisterWithReservationAsync("virtual-compute-b","Compute B","AUDIT",100,1,10,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>restartedStore.RegisterWithReservationAsync("virtual-restart-rejected","Rejected","AUDIT",100,1,9,default));
            Assert.False(await restarted.OrganizationMembers.AnyAsync(x=>x.Id=="virtual-restart-rejected"));
            Assert.Equal(9L,await restarted.OrganizationComputeReservations.SumAsync(x=>x.Units));
            Assert.Equal(9m,await new RacOrganizationComputeReservationStore(new Factory(options)).ReadReservedUnitsAsync(default));
            var migrationService=recovered.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
            var migrations=recovered.Database.GetMigrations().ToArray();
            var index=Array.FindIndex(migrations,x=>x.EndsWith("_OrganizationComputeReservations",StringComparison.Ordinal));
            Assert.True(index>0);
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>migrationService.MigrateAsync(migrations[index-1]));
            await using var afterRollback=new RacDbContext(options);
            Assert.Equal(9L,await afterRollback.OrganizationComputeReservations.SumAsync(x=>x.Units));
            Assert.Empty(await recovered.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
