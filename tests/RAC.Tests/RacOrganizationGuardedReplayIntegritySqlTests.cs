using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationGuardedReplayIntegritySqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    private sealed class FixtureClock(DateTimeOffset now):TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>now;
    }

    [Fact]
    public async Task Guarded_replay_accepts_only_exact_pending_history_and_reservation_without_repair()
    {
        if(!OperatingSystem.IsWindows())return;
        var catalog="RAC_ORG_REPLAY_TEST_"+Guid.NewGuid().ToString("N");
        var connection=new SqlConnectionStringBuilder
        {
            DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog=catalog,IntegratedSecurity=true,
            TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
        };
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(connection.ConnectionString).Options;
        var factory=new Factory(options);
        var now=DateTimeOffset.UtcNow;
        try
        {
            await using(var seed=factory.CreateDbContext())
            {
                await seed.Database.MigrateAsync();
                seed.OrganizationEvaluationPolicies.Add(new RacOrganizationEvaluationPolicy
                {
                    Id=1,IntervalSeconds=60,RequiredGaps=2,OwnerId=Guid.NewGuid(),RecordedUtc=now.AddMinutes(-10)
                });
                seed.OrganizationComputeBudgets.Add(new RacOrganizationComputeBudget
                    {Id=1,ApprovedUnits=100,RecordedUtc=now.AddMinutes(-10)});
                for(var i=0;i<2;i++)
                    seed.AgentTasks.Add(new RacAgentTaskRecord
                    {
                        Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",Description="Synthetic fixture",
                        Status="Pending",UpdatedUtc=now
                    });
                await seed.SaveChangesAsync();
            }
            Assert.True(await new RacOrganizationDemandEvaluationStore(factory,new FixtureClock(now.AddSeconds(-85)))
                .RecordAsync(Guid.NewGuid(),1,TimeSpan.FromMinutes(1),default));
            Assert.True(await new RacOrganizationDemandEvaluationStore(factory,new FixtureClock(now.AddSeconds(-20)))
                .RecordAsync(Guid.NewGuid(),1,TimeSpan.FromMinutes(1),default));

            var store=new RacOrganizationProvisioningStore(factory,new FixtureClock(now));
            Task<bool> Replay(string id)=>store.RegisterWithinPersistedPolicyAsync(
                id,"Fixture", "MARKET_DISCOVERY",100,1,1,default);
            const string valid="virtual-replay-valid";
            Assert.True(await Replay(valid));
            Assert.False(await Replay(valid));

            string[] modes=["missing-history","duplicate-history","wrong-history-time","wrong-reservation-time",
                "nonpending","essential","alias"];
            await using(var corrupt=factory.CreateDbContext())
            {
                foreach(var mode in modes)
                {
                    var id="virtual-replay-"+mode;
                    var proposal=RacOrganizationFactory.Create(id,"Fixture","MARKET_DISCOVERY");
                    // Deliberately corrupt synthetic persisted rows; never an operational repair.
                    var persistedId=mode=="alias"?id.ToUpperInvariant():id;
                    corrupt.OrganizationMembers.Add(new RacOrganizationMember
                    {
                        Id=persistedId,Name=proposal.Name,Role=proposal.Role,ReportsTo=proposal.ReportsTo,
                        Asset=proposal.Asset,State=mode=="nonpending"?"REGISTERED":proposal.State,
                        Essential=mode=="essential",CreatedUtc=now
                    });
                    corrupt.OrganizationComputeReservations.Add(new RacOrganizationComputeReservation
                    {
                        MemberId=persistedId,Units=1,RecordedUtc=mode=="wrong-reservation-time"?now.AddTicks(1):now
                    });
                    var count=mode=="missing-history"?0:mode=="duplicate-history"?2:1;
                    for(var i=0;i<count;i++)
                        corrupt.OrganizationLifecycle.Add(new RacOrganizationLifecycle
                        {
                            MemberId=persistedId,State=proposal.State,Reason="VIRTUAL_PROVISIONING_PROPOSAL",
                            RecordedUtc=mode=="wrong-history-time"?now.AddTicks(1):now
                        });
                }
                await corrupt.SaveChangesAsync();
            }

            await using var before=factory.CreateDbContext();
            var members=await before.OrganizationMembers.AsNoTracking().OrderBy(x=>x.Id).ToListAsync();
            var reservations=await before.OrganizationComputeReservations.AsNoTracking().OrderBy(x=>x.MemberId).ToListAsync();
            var history=await before.OrganizationLifecycle.AsNoTracking().OrderBy(x=>x.Id).ToListAsync();
            var errors=new List<(string Mode,Exception? Error)>();
            foreach(var mode in modes)
                errors.Add((mode,await Record.ExceptionAsync(()=>Replay("virtual-replay-"+mode))));
            Assert.False(await Replay(valid));

            await using var after=factory.CreateDbContext();
            Assert.Equal(members.Select(x=>(x.Id,x.State,x.Essential,x.CreatedUtc,Version:Convert.ToHexString(x.Version))),
                (await after.OrganizationMembers.AsNoTracking().OrderBy(x=>x.Id).ToListAsync())
                    .Select(x=>(x.Id,x.State,x.Essential,x.CreatedUtc,Version:Convert.ToHexString(x.Version))));
            Assert.Equal(reservations.Select(x=>(x.MemberId,x.Units,x.RecordedUtc)),
                (await after.OrganizationComputeReservations.AsNoTracking().OrderBy(x=>x.MemberId).ToListAsync())
                    .Select(x=>(x.MemberId,x.Units,x.RecordedUtc)));
            Assert.Equal(history.Select(x=>(x.Id,x.MemberId,x.State,x.Reason,x.RecordedUtc)),
                (await after.OrganizationLifecycle.AsNoTracking().OrderBy(x=>x.Id).ToListAsync())
                    .Select(x=>(x.Id,x.MemberId,x.State,x.Reason,x.RecordedUtc)));
            Assert.Empty(await after.AgentCredentials.ToListAsync());
            Assert.Empty(await after.Orders.ToListAsync());
            Assert.Empty(await after.TestnetOrders.ToListAsync());

            var improperlyAccepted=errors.Where(x=>x.Error is not InvalidOperationException).Select(x=>x.Mode).ToArray();
            Assert.Empty(improperlyAccepted);
        }
        finally
        {
            // Only this exact disposable GUID catalog can be destroyed.
            if(connection.DataSource!=@"(localdb)\MSSQLLocalDB"||connection.InitialCatalog!=catalog||
                !catalog.StartsWith("RAC_ORG_REPLAY_TEST_",StringComparison.Ordinal)||
                !Guid.TryParseExact(catalog["RAC_ORG_REPLAY_TEST_".Length..],"N",out _))
                throw new InvalidOperationException("Unexpected disposable test database.");
            await using var cleanup=factory.CreateDbContext();
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
