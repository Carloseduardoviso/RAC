using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationScopedDemandSqlTests
{
    private sealed class FixtureClock(DateTimeOffset now):TimeProvider
    {
        public DateTimeOffset Now{get;set;}=now;
        public override DateTimeOffset GetUtcNow()=>Now;
    }

    private sealed class Fixture:IDbContextFactory<RacDbContext>,IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options;
        public DateTimeOffset Now{get;}=DateTimeOffset.UtcNow;
        private Fixture(DbContextOptions<RacDbContext> options){this.options=options;}
        public RacDbContext CreateDbContext()=>new(options);
        public static async Task<Fixture> CreateAsync(bool legacySchema=false)
        {
            var cs=new SqlConnectionStringBuilder{
                DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_ORG_SCOPE_TEST_"+Guid.NewGuid().ToString("N"),
                IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15}.ConnectionString;
            var fixture=new Fixture(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options);
            try
            {
                await using var db=fixture.CreateDbContext();
                if(legacySchema)await db.GetService<IMigrator>().MigrateAsync("20261223172000_KnowledgeAclReceipts");
                else await db.Database.MigrateAsync();
                db.OrganizationEvaluationPolicies.Add(new RacOrganizationEvaluationPolicy{Id=1,IntervalSeconds=60,RequiredGaps=2,
                    OwnerId=Guid.NewGuid(),RecordedUtc=fixture.Now.AddMinutes(-20)});
                db.OrganizationComputeBudgets.Add(new RacOrganizationComputeBudget{Id=1,ApprovedUnits=100,RecordedUtc=fixture.Now.AddMinutes(-20)});
                await db.SaveChangesAsync();
                return fixture;
            }
            catch{await fixture.DisposeAsync();throw;}
        }
        public async Task CurrentGapAsync(string specialist="daniel",int count=2)
        {
            await using var db=CreateDbContext();
            foreach(var task in await db.AgentTasks.ToListAsync())task.Status="Completed";
            for(var i=0;i<count;i++)
                db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist=specialist,
                    Description="Fictitious demand",Status="Pending",UpdatedUtc=Now});
            await db.SaveChangesAsync();
        }
        public async Task LegacyGapHistoryAsync()
        {
            await using var db=CreateDbContext();
            db.OrganizationDemandEvaluations.AddRange(
                new RacOrganizationDemandEvaluation{Id=Guid.NewGuid(),RecordedUtc=Now.AddSeconds(-85),HasGap=true},
                new RacOrganizationDemandEvaluation{Id=Guid.NewGuid(),RecordedUtc=Now.AddSeconds(-20),HasGap=true});
            await db.SaveChangesAsync();
        }
        public async ValueTask DisposeAsync()
        {await using var db=CreateDbContext();await db.Database.EnsureDeletedAsync();}
    }

    private static RacOrganizationCapacityPolicy.Limits Limits=>new(100,50,TimeSpan.FromMinutes(1),2);
    private static RacOrganizationCapacityPolicy.Snapshot Declared=>new(0,1,0,0,10,100,null);

    [Fact]
    public async Task Legacy_unscoped_observations_cannot_qualify_current_target_for_guarded_provisioning()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        await fixture.LegacyGapHistoryAsync();await fixture.CurrentGapAsync();
        var store=new RacOrganizationProvisioningStore(fixture);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.RegisterWithinPersistedPolicyAsync(
            "virtual-legacy-scope","Legacy scope","MARKET_DISCOVERY",50,1,1,default));
        await using var db=fixture.CreateDbContext();
        Assert.Equal(2,await db.OrganizationDemandEvaluations.CountAsync());
        Assert.False(await db.OrganizationMembers.AnyAsync(x=>x.Id=="virtual-legacy-scope"));
        Assert.Empty(await db.OrganizationComputeReservations.ToListAsync());
        Assert.Empty(await db.Orders.ToListAsync());
        Assert.Empty(await db.TestnetOrders.ToListAsync());
    }

    [Fact]
    public async Task Legacy_unscoped_observations_cannot_authorize_strict_capacity()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        await fixture.LegacyGapHistoryAsync();await fixture.CurrentGapAsync();
        var reader=new RacOrganizationCapacityReader(fixture);
        var recommendation=await reader.EvaluateAsync(Limits,Declared,fixture.Now,100,default,true);
        Assert.Equal(0,recommendation.CandidateCount);
        Assert.False(recommendation.TradingAuthorized);
    }

    [Fact]
    public async Task Legacy_unscoped_observations_cannot_plan_current_gap()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        await fixture.LegacyGapHistoryAsync();await fixture.CurrentGapAsync();
        var hiring=new RacOrganizationHiringReader(fixture);
        Assert.Empty(await hiring.EvaluateWithinBudgetAsync(Guid.NewGuid(),1,10,Limits,Declared,fixture.Now,100,default));
        await using var db=fixture.CreateDbContext();
        Assert.Equal(21,await db.OrganizationMembers.CountAsync());
        Assert.Equal(2,await db.OrganizationDemandEvaluations.CountAsync());
        Assert.Empty(await db.OrganizationComputeReservations.ToListAsync());
    }

    private static async Task<bool> Capture(Fixture fixture,DateTimeOffset time,int capacity=1,Guid? id=null)
        =>await new RacOrganizationDemandEvaluationStore(fixture,new FixtureClock(time))
            .RecordAsync(id??Guid.NewGuid(),capacity,TimeSpan.FromMinutes(1),default);

    private static Task<IReadOnlyList<RacOrganizationHiringPolicy.Recommendation>> Plan(Fixture fixture,int capacity=1)
        =>new RacOrganizationHiringReader(fixture).EvaluateWithinBudgetAsync(Guid.NewGuid(),capacity,10,Limits,Declared,fixture.Now,100,default);

    private static Task<bool> Register(Fixture fixture,string role="MARKET_DISCOVERY",int capacity=1)
        =>new RacOrganizationProvisioningStore(fixture,new FixtureClock(fixture.Now)).RegisterWithinPersistedPolicyAsync(
            "virtual-scoped-demand","Scoped fixture",role,50,1,capacity,default);

    [Fact]
    public async Task Actual_collector_receipts_same_scope_qualify_only_current_gap_and_reserve_pending_once()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        await fixture.CurrentGapAsync();
        var first=Guid.NewGuid();
        Assert.True(await Capture(fixture,fixture.Now.AddSeconds(-85),id:first));
        Assert.False(await Capture(fixture,fixture.Now.AddSeconds(-85),id:first));
        Assert.True(await Capture(fixture,fixture.Now.AddSeconds(-20)));
        await using(var db=fixture.CreateDbContext())
        {
            Assert.False(db.Database.HasPendingModelChanges());
            var receipts=await db.OrganizationDemandEvaluationEvidence.AsNoTracking().OrderBy(x=>x.RecordedUtc).ToListAsync();
            Assert.Equal(2,receipts.Count);
            Assert.All(receipts,r=>{Assert.Equal(1,r.CapacityPerSpecialist);Assert.Equal(64,r.EvidenceSha256.Length);Assert.Contains("MARKET_DISCOVERY",r.GapsJson);});
            Assert.NotEqual(receipts[0].EvidenceSha256,receipts[1].EvidenceSha256);
            await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync("UPDATE [rac].[OrganizationDemandEvaluationEvidence] SET [CapacityPerSpecialist]=2"));
            await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync("DELETE FROM [rac].[OrganizationDemandEvaluationEvidence]"));
        }
        var proposal=Assert.Single(await Plan(fixture));
        Assert.Equal("MARKET_DISCOVERY",proposal.Proposal.Role);
        Assert.Equal("PENDING_HOMOLOGATION",proposal.Proposal.State);
        Assert.False(proposal.Proposal.TradingAuthorized);
        Assert.True(await Register(fixture));
        Assert.False(await Register(fixture));
        await using var final=fixture.CreateDbContext();
        var member=await final.OrganizationMembers.SingleAsync(x=>x.Id=="virtual-scoped-demand");
        Assert.Equal("PENDING_HOMOLOGATION",member.State);
        Assert.Single(await final.OrganizationComputeReservations.ToListAsync());
        Assert.Single(await final.OrganizationLifecycle.Where(x=>x.MemberId==member.Id).ToListAsync());
        Assert.Empty(await final.AgentCredentials.ToListAsync());
        Assert.Empty(await final.Orders.ToListAsync());
        Assert.Empty(await final.TestnetOrders.ToListAsync());
    }

    [Theory]
    [InlineData("role-switch")]
    [InlineData("capacity-switch")]
    [InlineData("empty-window")]
    [InlineData("stale")]
    [InlineData("policy-change")]
    [InlineData("current-gap-gone")]
    [InlineData("legacy-tail")]
    public async Task Scope_assumptions_and_exact_consecutive_windows_fail_closed(string mode)
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        await fixture.CurrentGapAsync(count:4);
        var first=fixture.Now.AddSeconds(mode=="stale"?-300:-85);
        Assert.True(await Capture(fixture,first));
        if(mode=="role-switch")await fixture.CurrentGapAsync("gabriel",4);
        if(mode=="empty-window")await fixture.CurrentGapAsync(count:0);
        if(mode=="policy-change")
        {
            await using var db=fixture.CreateDbContext();
            var policy=await db.OrganizationEvaluationPolicies.SingleAsync();
            policy.RecordedUtc=fixture.Now.AddSeconds(-40);
            await db.SaveChangesAsync();
        }
        Assert.True(await Capture(fixture,fixture.Now.AddSeconds(-20),mode=="capacity-switch"?2:1));
        if(mode=="empty-window")await fixture.CurrentGapAsync(count:4);
        if(mode=="current-gap-gone")await fixture.CurrentGapAsync(count:0);
        if(mode=="legacy-tail")
        {
            // A latest legacy observation cannot be skipped to use old receipts.
            await using var db=fixture.CreateDbContext();
            db.OrganizationDemandEvaluations.Add(new RacOrganizationDemandEvaluation{Id=Guid.NewGuid(),RecordedUtc=fixture.Now.AddSeconds(-1),HasGap=true});
            await db.SaveChangesAsync();
        }
        Assert.Empty(await Plan(fixture,mode=="capacity-switch"?2:1));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Register(fixture,mode=="role-switch"?"QUANTITATIVE_RESEARCH":"MARKET_DISCOVERY",mode=="capacity-switch"?2:1));
        await using var final=fixture.CreateDbContext();
        Assert.Equal(21,await final.OrganizationMembers.CountAsync());
        Assert.Empty(await final.OrganizationComputeReservations.ToListAsync());
    }

    [Fact]
    public async Task Corrupt_receipt_and_rollback_upgrade_do_not_backfill_legacy_observations()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync(legacySchema:true);
        await fixture.LegacyGapHistoryAsync();await fixture.CurrentGapAsync();
        await using(var db=fixture.CreateDbContext())
        {
            await db.Database.MigrateAsync();
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.Equal(2,await db.OrganizationDemandEvaluations.CountAsync());
            Assert.Empty(await db.OrganizationDemandEvaluationEvidence.ToListAsync());
            var last=await db.OrganizationDemandEvaluations.AsNoTracking().OrderByDescending(x=>x.RecordedUtc).FirstAsync();
            var policy=await db.OrganizationEvaluationPolicies.AsNoTracking().SingleAsync();
            db.OrganizationDemandEvaluationEvidence.Add(new RacOrganizationDemandEvaluationEvidence{
                EvaluationId=last.Id,RecordedUtc=last.RecordedUtc,PolicyRecordedUtc=policy.RecordedUtc,CapacityPerSpecialist=1,
                GapsJson="[]",EvidenceSha256=new string('A',64)});
            await db.SaveChangesAsync();
        }
        Assert.Empty(await Plan(fixture));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Register(fixture));
        await using(var db=fixture.CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261223172000_KnowledgeAclReceipts");
            Assert.Equal(2,await db.OrganizationDemandEvaluations.CountAsync());
            await db.Database.MigrateAsync();
            Assert.Equal(2,await db.OrganizationDemandEvaluations.CountAsync());
            Assert.Empty(await db.OrganizationDemandEvaluationEvidence.ToListAsync());
        }
        Assert.Empty(await Plan(fixture));
    }

    [Fact]
    public async Task Concurrent_capture_and_provisioning_serialize_without_duplicate_receipts_or_reservations()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        await fixture.CurrentGapAsync(count:4);
        var first=Guid.NewGuid();
        var recordings=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>Capture(fixture,fixture.Now.AddSeconds(-85),id:first)));
        Assert.Single(recordings,x=>x);
        Assert.True(await Capture(fixture,fixture.Now.AddSeconds(-20)));
        var registrations=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>Register(fixture)));
        Assert.Single(registrations,x=>x);
        await using var db=fixture.CreateDbContext();
        Assert.Equal(2,await db.OrganizationDemandEvaluationEvidence.CountAsync());
        Assert.Equal(2,await db.OrganizationDemandEvaluations.CountAsync());
        Assert.Single(await db.OrganizationComputeReservations.ToListAsync());
    }

    [Fact]
    public async Task Receipt_scope_asset_switch_is_rejected_without_supplying_paper_source()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        await using(var db=fixture.CreateDbContext())
        {
            var policy=await db.OrganizationEvaluationPolicies.AsNoTracking().SingleAsync();
            // Synthetic contract fixture only. Collector currently derives
            // specialist gaps; no PAPER source, order or financial data read.
            foreach(var (time,asset) in new[]{(fixture.Now.AddSeconds(-85),"BTC"),(fixture.Now.AddSeconds(-20),"ETH")})
            {
                var header=new RacOrganizationDemandEvaluation{Id=Guid.NewGuid(),RecordedUtc=time,HasGap=true};
                db.OrganizationDemandEvaluations.Add(header);
                db.OrganizationDemandEvaluationEvidence.Add(RacOrganizationSustainedDemand.Create(header,policy,1,
                    [new RacOrganizationDemand.Gap("PAPER_TRADING",asset,2,1,1)]));
            }
            await db.SaveChangesAsync();
        }
        await using var verify=fixture.CreateDbContext();
        await using var tx=await verify.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var currentPolicy=await verify.OrganizationEvaluationPolicies.AsNoTracking().SingleAsync();
        Assert.Empty(await RacOrganizationSustainedDemand.ReadScopesAsync(verify,1,currentPolicy,fixture.Now,null,TimeSpan.FromMinutes(1),2,default));
        await tx.CommitAsync();
    }

    [Fact]
    public async Task Receipt_write_failure_rolls_back_header_and_capacity_workflow_remains_blocked()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var fixture=await Fixture.CreateAsync();
        await fixture.CurrentGapAsync();
        await using(var db=fixture.CreateDbContext())
            await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER rac.TR_FixtureDemandReceiptFailure ON rac.OrganizationDemandEvaluationEvidence AFTER INSERT AS BEGIN SET NOCOUNT ON; THROW 51099, 'Fixture receipt failure', 1; END");
        await Assert.ThrowsAsync<DbUpdateException>(()=>Capture(fixture,fixture.Now.AddSeconds(-20)));
        await using var final=fixture.CreateDbContext();
        Assert.Empty(await final.OrganizationDemandEvaluations.ToListAsync());
        Assert.Empty(await final.OrganizationDemandEvaluationEvidence.ToListAsync());
        Assert.Equal(21,await final.OrganizationMembers.CountAsync());
        Assert.Empty(await final.OrganizationComputeReservations.ToListAsync());
    }
}