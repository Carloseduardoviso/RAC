using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;
namespace RAC.Tests;

public sealed class RacOrganizationProvisioningSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }
    [Fact]
    public async Task ProposalPersistsOnceAndCannotReplaceIdentity()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_PROVISION_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options)) await db.Database.MigrateAsync();
            var store=new RacOrganizationProvisioningStore(new Factory(options));
            var attempts=await Task.WhenAll(Enumerable.Range(0,8).Select(_=>store.RegisterAsync("virtual-audit-1","Audit 1","AUDIT",default)));
            Assert.Single(attempts.Where(x=>x));
            Assert.False(await store.RegisterAsync("virtual-audit-1","Audit 1","AUDIT",default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.RegisterAsync("virtual-audit-1","Other","AUDIT",default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.RegisterAsync("ana","Other","AUDIT",default));
            await using var read=new RacDbContext(options);
            Assert.Equal(22,await read.OrganizationMembers.CountAsync());
            Assert.Equal(22,await read.OrganizationLifecycle.CountAsync());
            var member=await read.OrganizationMembers.SingleAsync(x=>x.Id=="virtual-audit-1");
            Assert.Equal("PENDING_HOMOLOGATION",member.State);
            Assert.Equal("carlos",member.ReportsTo);
            Assert.False(member.Essential);
            Assert.Empty(await read.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
