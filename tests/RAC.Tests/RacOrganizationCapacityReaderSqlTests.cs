using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationCapacityReaderSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [Fact]
    public async Task PersistentCountsOverrideDeclaredCounts()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_CAPACITY_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=new RacDbContext(options);
            await db.Database.MigrateAsync();
            Assert.Empty(await db.OrganizationEvaluationPolicies.ToListAsync());
            db.OrganizationEvaluationPolicies.Add(new RAC.Domain.RacOrganizationEvaluationPolicy
                {Id=1,IntervalSeconds=60,RequiredGaps=2,OwnerId=Guid.NewGuid(),RecordedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            await using(var policyRecovery=new RacDbContext(options))
                Assert.Equal(60,(await policyRecovery.OrganizationEvaluationPolicies.SingleAsync()).IntervalSeconds);
            var policies=new RacOrganizationEvaluationPolicyStore(factory);
            var previous=await policies.ReadAsync(default);
            var owner=Guid.NewGuid();
            Assert.True(await policies.SetAsync(120,3,previous!.RecordedUtc,owner,default));
            var current=await new RacOrganizationEvaluationPolicyStore(new Factory(options)).ReadAsync(default);
            Assert.Equal(owner,current!.OwnerId);
            Assert.Equal(120,current.IntervalSeconds);
            Assert.Equal(3,current.RequiredGaps);
            Assert.False(await policies.SetAsync(120,3,current.RecordedUtc,owner,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>policies.SetAsync(60,2,previous.RecordedUtc,owner,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>policies.SetAsync(1,2,current.RecordedUtc,owner,default));
            var audit=await db.OrganizationEvaluationPolicyChanges.AsNoTracking().SingleAsync();
            Assert.Equal(owner,audit.OwnerId);
            Assert.Equal(60,audit.PreviousSeconds);
            Assert.Equal(120,audit.IntervalSeconds);
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRawAsync("DELETE FROM [rac].[OrganizationEvaluationPolicyChanges]"));
            var evaluations=new RacOrganizationDemandEvaluationStore(factory);
            var evaluationId=Guid.NewGuid();
            Assert.True(await evaluations.RecordAsync(evaluationId,1,TimeSpan.FromHours(1),default));
            Assert.False(await evaluations.RecordAsync(evaluationId,1,TimeSpan.FromHours(1),default));
            Assert.False(await new RacOrganizationDemandEvaluationStore(new Factory(options))
                .RecordAsync(Guid.NewGuid(),1,TimeSpan.FromHours(1),default));
            Assert.False(await evaluations.RecordAsync(Guid.NewGuid(),1,TimeSpan.FromTicks(1),default));
            Assert.Single(await db.OrganizationDemandEvaluations.AsNoTracking().ToListAsync());
            var reader=new RacOrganizationCapacityReader(factory);
            var limits=new RacOrganizationCapacityPolicy.Limits(100,22,TimeSpan.FromMinutes(1),2);
            var evidence=new RacOrganizationCapacityPolicy.Snapshot(21,1,0,0,5,2,null);
            var now=DateTimeOffset.UtcNow;
            Assert.Equal(1,(await reader.EvaluateAsync(limits,evidence,now,100,default)).CandidateCount);
            var hiring=new RacOrganizationHiringReader(factory);
            Assert.Empty(await hiring.EvaluateWithinBudgetAsync(Guid.NewGuid(),1,10,limits,evidence,now,100,default));
            var missing=await reader.EvaluateAsync(limits,evidence,now,100,default,true);
            Assert.Equal("BUDGET_NOT_CONFIGURED",missing.Reason);
            Assert.False(missing.TradingAuthorized);
            var budgets=new RacOrganizationComputeBudgetStore(factory);
            Assert.True(await budgets.SetAsync(5,null,Guid.NewGuid(),default));
            var over=await reader.EvaluateAsync(limits,evidence,now,100,default,true);
            Assert.True(over.OwnerApprovalRequired);
            Assert.Equal(0,over.CandidateCount);
            Assert.False(over.TradingAuthorized);
            Assert.Empty(await hiring.EvaluateWithinBudgetAsync(Guid.NewGuid(),1,10,limits,evidence,now,100,default));
            var store=new RacOrganizationProvisioningStore(factory);
            Assert.True(await store.RegisterWithinCapacityAsync("virtual-capacity-1","Capacity 1","MARKET_DISCOVERY",22,default));
            Assert.False(await store.RegisterWithinCapacityAsync("virtual-capacity-1","Capacity 1","MARKET_DISCOVERY",22,default));
            Assert.True(await budgets.SetAsync(100,5,Guid.NewGuid(),default));
            var recoveredReader=new RacOrganizationCapacityReader(new Factory(options));
            var cooldown=await recoveredReader.EvaluateAsync(limits with { MaxAgents=100, MinimumInterval=TimeSpan.FromHours(1) },
                evidence with { LastChange=null },DateTimeOffset.UtcNow,100,default,true);
            Assert.Equal("COOLDOWN",cooldown.Reason);
            Assert.Equal(0,cooldown.CandidateCount);
            Assert.False(cooldown.TradingAuthorized);
            // A persisted owner policy overrides less strict caller-provided limits.
            var strictUnconfiguredOptions=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
                @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_POLICY_MISSING_"+
                Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
            try
            {
                await using(var isolated=new RacDbContext(strictUnconfiguredOptions))
                    await isolated.Database.MigrateAsync();
                var unconfigured=await new RacOrganizationCapacityReader(new Factory(strictUnconfiguredOptions))
                    .EvaluateAsync(limits,evidence,now,100,default,true);
                Assert.Equal("BUDGET_NOT_CONFIGURED",unconfigured.Reason);

                await using(var isolated=new RacDbContext(strictUnconfiguredOptions))
                {
                    isolated.OrganizationComputeBudgets.Add(new RAC.Domain.RacOrganizationComputeBudget
                        {Id=1,ApprovedUnits=100,RecordedUtc=DateTimeOffset.UtcNow});
                    await isolated.SaveChangesAsync();
                }
                var blocked=await new RacOrganizationCapacityReader(new Factory(strictUnconfiguredOptions))
                    .EvaluateAsync(limits,evidence,now,100,default,true);
                Assert.Equal("EVALUATION_POLICY_NOT_CONFIGURED",blocked.Reason);
                var isolatedHiring=new RacOrganizationHiringReader(new Factory(strictUnconfiguredOptions));
                Assert.Empty(await isolatedHiring.EvaluateWithinBudgetAsync(
                    Guid.NewGuid(),1,2,limits,evidence,now,100,default));
                Assert.Equal(0,blocked.CandidateCount);
                Assert.False(blocked.TradingAuthorized);
            }
            finally
            {
                await using var isolated=new RacDbContext(strictUnconfiguredOptions);
                await isolated.Database.EnsureDeletedAsync();
            }
            var strictTemporal=await recoveredReader.EvaluateAsync(
                limits with {MinimumInterval=TimeSpan.FromMinutes(1),RequiredConsecutiveGaps=2},
                evidence with {LastChange=null},DateTimeOffset.UtcNow,100,default,true);
            Assert.Equal(0,strictTemporal.CandidateCount);
            Assert.False(strictTemporal.TradingAuthorized);
            Assert.Equal("COOLDOWN",strictTemporal.Reason);
            var unsupported=await recoveredReader.EvaluateAsync(limits with { MaxAgents=100 },
                evidence with { ConsecutiveGaps=100 },DateTimeOffset.UtcNow.AddMinutes(3),100,default,true);
            Assert.Equal(0,unsupported.CandidateCount);
            Assert.False(unsupported.TradingAuthorized);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.RegisterWithinCapacityAsync("virtual-capacity-2","Capacity 2","MARKET_DISCOVERY",22,default));
            var result=await reader.EvaluateAsync(limits,evidence,now,100,default);
            Assert.Equal(0,result.CandidateCount);
            Assert.False(result.TradingAuthorized);
            Assert.True((await reader.EvaluateAsync(limits,evidence,now,101,default)).OwnerApprovalRequired);
            async Task<bool> Attempt(int index)
            {
                try
                {
                    return await new RacOrganizationProvisioningStore(factory)
                        .RegisterWithinCapacityAsync("virtual-race-"+index,"Race "+index,"MARKET_DISCOVERY",23,default);
                }
                catch(InvalidOperationException ex) when(ex.Message=="Organization capacity exhausted.")
                {
                    return false;
                }
            }
            var results=await Task.WhenAll(Enumerable.Range(0,8).Select(Attempt));
            Assert.Single(results,x=>x);
            await using var recovered=new RacDbContext(options);
            Assert.Equal(23,await recovered.OrganizationMembers.CountAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(()=>new RacOrganizationProvisioningStore(factory)
                .RegisterWithinCapacityAsync("virtual-recovery-limit","Recovery limit","MARKET_DISCOVERY",23,default));
            Assert.Equal(23,await db.OrganizationMembers.CountAsync());
            Assert.Equal(23,await db.OrganizationLifecycle.CountAsync());
            var reservations=new RacOrganizationComputeReservationStore(factory);
            Assert.True(await reservations.ReserveAsync("virtual-capacity-1",100,100,default));
            var persisted=await reader.EvaluateAsync(limits with { MaxAgents=100 },evidence,now,100,default);
            Assert.Equal(0,persisted.CandidateCount);
            Assert.False(persisted.TradingAuthorized);
            await Assert.ThrowsAsync<ArgumentException>(()=>reader.EvaluateAsync(limits,evidence with { UsedAndReservedUnits=-1 },now,100,default));
            Assert.Empty(await db.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
