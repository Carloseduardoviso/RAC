using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacAgentLeaseExpiryAtomicSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    private static DbContextOptions<RacDbContext> Options()=>new DbContextOptionsBuilder<RacDbContext>()
        .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_LEASE_EXPIRY_ATOMIC_"+
            Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;

    private static async Task RecordExpiredLease(DbContextOptions<RacDbContext> options,string agent)
    {
        await using var db=new RacDbContext(options);
        var past=DateTimeOffset.UtcNow.AddMinutes(-2);
        db.OrganizationLifecycle.Add(new RacOrganizationLifecycle
        {
            MemberId=agent,State="ACTIVE",RecordedUtc=past,
            Reason="HOMOLOGATION_START:"+past.AddMinutes(1).UtcDateTime.ToString("O")
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Stale_expiry_observation_cannot_stop_a_fresh_lease_or_revoke_its_credential()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=Options();
        var factory=new Factory(options);
        try
        {
            await using(var db=new RacDbContext(options))await db.Database.MigrateAsync();
            var store=new RacAgentHomologationStore(factory);
            var credentials=new RacAgentCredentialStore(factory);
            await store.StartAsync("ana",5,default);
            await RecordExpiredLease(options,"ana");
            var observed=await store.ActiveUntilAsync("ana",default);
            Assert.NotNull(observed);Assert.True(observed<=DateTimeOffset.UtcNow);

            // Simulates authorized administrator stopping and then restarting
            // before an already-scheduled sweep executes its cleanup action.
            Assert.True(await store.StopAsync("ana",default));
            var freshUntil=await store.StartAsync("ana",5,default);
            var fresh=await credentials.IssueAsync("ana",1,default);
            Assert.NotNull(await credentials.AuthenticateAsync(fresh.Token,default));
            Assert.False(await store.ExpireIfDueAsync("ana",default));
            Assert.Equal(freshUntil,await store.ActiveUntilAsync("ana",default));
            Assert.NotNull(await credentials.AuthenticateAsync(fresh.Token,default));
            await using(var check=new RacDbContext(options))
            {
                Assert.Equal("ACTIVE",(await check.OrganizationMembers.SingleAsync(x=>x.Id=="ana")).State);
                Assert.Equal(1,await check.OrganizationLifecycle.CountAsync(x=>x.MemberId=="ana"&&x.Reason=="HOMOLOGATION_STOP"));
                Assert.Equal(1,await check.AgentCredentials.CountAsync(x=>x.AgentId=="ana"&&x.RevokedUtc==null));
                Assert.Empty(await check.Orders.ToListAsync());
                Assert.Empty(await check.TestnetOrders.ToListAsync());
            }
            Assert.True(await store.StopAsync("ana",default)); // explicit owner stop remains effective
            Assert.Null(await credentials.AuthenticateAsync(fresh.Token,default));
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task Concurrent_expiry_cleanup_records_exactly_one_stop_and_revokes_due_credential()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=Options();
        var factory=new Factory(options);
        try
        {
            await using(var db=new RacDbContext(options))await db.Database.MigrateAsync();
            var store=new RacAgentHomologationStore(factory);
            var credentials=new RacAgentCredentialStore(factory);
            await store.StartAsync("rebeca",5,default);
            var issued=await credentials.IssueAsync("rebeca",1,default);
            await RecordExpiredLease(options,"rebeca");
            Assert.Null(await credentials.AuthenticateAsync(issued.Token,default));
            var outcomes=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>
                new RacAgentHomologationStore(factory).ExpireIfDueAsync("rebeca",default)));
            Assert.Single(outcomes,x=>x);
            await using var check=new RacDbContext(options);
            Assert.Equal("REGISTERED",(await check.OrganizationMembers.SingleAsync(x=>x.Id=="rebeca")).State);
            Assert.Equal(1,await check.OrganizationLifecycle.CountAsync(x=>x.MemberId=="rebeca"&&x.Reason=="HOMOLOGATION_STOP"));
            Assert.Equal(0,await check.AgentCredentials.CountAsync(x=>x.AgentId=="rebeca"&&x.RevokedUtc==null));
            Assert.Empty(await check.Orders.ToListAsync());
            Assert.Empty(await check.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
