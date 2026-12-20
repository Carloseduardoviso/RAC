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
            Assert.Single(attempts,x=>x);
            Assert.False(await store.RegisterAsync("virtual-audit-1","Audit 1","AUDIT",default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.RegisterAsync("virtual-audit-1","Other","AUDIT",default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.RegisterAsync("ana","Other","AUDIT",default));
            await using var read=new RacDbContext(options);
            Assert.Equal(22,await read.OrganizationMembers.CountAsync());
            Assert.Equal(22,await read.OrganizationLifecycle.CountAsync());
            var history=await read.OrganizationLifecycle.SingleAsync(x=>x.MemberId=="virtual-audit-1");
            Assert.Equal("VIRTUAL_PROVISIONING_PROPOSAL",history.Reason);
            Assert.Equal("PENDING_HOMOLOGATION",history.State);
            Assert.False(await new RacOrganizationProvisioningStore(new Factory(options)).RegisterAsync("virtual-audit-1","Audit 1","AUDIT",default));
            Assert.Equal(22,await read.OrganizationLifecycle.CountAsync());
            var member=await read.OrganizationMembers.SingleAsync(x=>x.Id=="virtual-audit-1");
            Assert.Equal("PENDING_HOMOLOGATION",member.State);
            Assert.Equal("carlos",member.ReportsTo);
            Assert.False(member.Essential);
            Assert.True(await store.RegisterAsync("virtual-paper-1","Paper 1","PAPER_TRADING",default," btc "));
            Assert.False(await store.RegisterAsync("virtual-paper-1","Paper 1","PAPER_TRADING",default,"BTC"));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.RegisterAsync("virtual-paper-1","Paper 1","PAPER_TRADING",default,"ETH"));
            var initial=await read.OrganizationMembers.Where(x=>x.Id.StartsWith("market-")).ToListAsync();
            Assert.Equal(12,initial.Count);
            Assert.All(initial,x=>Assert.Equal(x.Id.Substring(7).ToUpperInvariant(),x.Asset));
            Assert.Equal("BTC",(await read.OrganizationMembers.SingleAsync(x=>x.Id=="virtual-paper-1")).Asset);
            Assert.Null(member.Asset);
            Assert.Empty(await read.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
