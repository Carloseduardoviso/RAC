using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationGuardedProvisioningSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options): IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    private sealed class FixtureClock(DateTimeOffset now):TimeProvider
    {public override DateTimeOffset GetUtcNow()=>now;}

    [Fact]
    public async Task GuardedRegistrationFailsClosedAndIsAtomicUnderConcurrentAttempts()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_GUARDED_"+
            Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using(var seed=new RacDbContext(options)) await seed.Database.MigrateAsync();
            var store=new RacOrganizationProvisioningStore(factory);
            const string id="virtual-guarded-a";
            async Task AttemptBlocked(string reason)
            {
                var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>
                    store.RegisterWithinPersistedPolicyAsync(id,"Guarded A","MARKET_DISCOVERY",23,1,1,default));
                Assert.Equal(reason,error.Message);
                await using var check=new RacDbContext(options);
                Assert.False(await check.OrganizationMembers.AnyAsync(x=>x.Id==id));
                Assert.False(await check.OrganizationComputeReservations.AnyAsync(x=>x.MemberId==id));
                Assert.False(await check.OrganizationLifecycle.AnyAsync(x=>x.MemberId==id));
                Assert.Empty(await check.TestnetOrders.ToListAsync());
            }
            await AttemptBlocked("Compute budget not configured.");
            var budget=new RacOrganizationComputeBudgetStore(factory);
            Assert.True(await budget.SetAsync(5,null,Guid.NewGuid(),default));
            await AttemptBlocked("Evaluation policy not configured.");
            var owner=Guid.NewGuid();
            var policy=new RacOrganizationEvaluationPolicyStore(factory);
            Assert.True(await policy.SetAsync(60,2,null,owner,default));
            await AttemptBlocked("Sustained demand not verified.");

            await using(var setup=new RacDbContext(options))
            {
                setup.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),
                    Leader="rebeca",Specialist="daniel",Description="MARKET_DISCOVERY",
                    Status="Pending",UpdatedUtc=DateTimeOffset.UtcNow});
                setup.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),
                    Leader="rebeca",Specialist="daniel",Description="MARKET_DISCOVERY",
                    Status="Running",UpdatedUtc=DateTimeOffset.UtcNow});
                await setup.SaveChangesAsync();
            }
            // Historical fixture booleans do not establish scoped evidence. Use
            // the real SQL collector at two deterministic consecutive windows.
            var observed=DateTimeOffset.UtcNow.AddMinutes(3);
            Assert.True(await new RacOrganizationDemandEvaluationStore(factory,new FixtureClock(observed.AddSeconds(-85)))
                .RecordAsync(Guid.NewGuid(),1,TimeSpan.FromMinutes(1),default));
            Assert.True(await new RacOrganizationDemandEvaluationStore(factory,new FixtureClock(observed.AddSeconds(-20)))
                .RecordAsync(Guid.NewGuid(),1,TimeSpan.FromMinutes(1),default));
            async Task<bool> Attempt(int index)
            {
                try
                {
                    return await new RacOrganizationProvisioningStore(factory,new FixtureClock(observed))
                        .RegisterWithinPersistedPolicyAsync("virtual-guarded-"+index,
                            "Guarded "+index,"MARKET_DISCOVERY",23,1,1,default);
                }
                catch(InvalidOperationException ex) when(ex.Message=="Evaluation cooldown active." ||
                    ex.Message=="Sustained demand not verified." ||
                    ex.Message=="Current capacity gap not verified.") {return false;}
            }
            var results=await Task.WhenAll(Enumerable.Range(0,6).Select(Attempt));
            Assert.Single(results,x=>x);
            await using var final=new RacDbContext(options);
            Assert.Equal(1,await final.OrganizationMembers.CountAsync(x=>x.Id.StartsWith("virtual-guarded-")));
            Assert.Equal(1,await final.OrganizationComputeReservations.CountAsync(
                x=>x.MemberId.StartsWith("virtual-guarded-")));
            Assert.Equal(1,await final.OrganizationLifecycle.CountAsync(
                x=>x.MemberId.StartsWith("virtual-guarded-")));
            Assert.Empty(await final.TestnetOrders.ToListAsync());
            Assert.Empty(await final.Orders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
