using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationDrainAdmissionSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    private static async Task Fixture(Func<Factory,Task> action)
    {
        Assert.True(OperatingSystem.IsWindows());
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_DRAIN_ADMISSION_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using(var db=factory.CreateDbContext()) await db.Database.MigrateAsync();
            await action(factory);
            await using var check=factory.CreateDbContext();
            Assert.False(await check.Orders.AnyAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var cleanup=factory.CreateDbContext();
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private static async Task State(Factory factory,string id,string state)
    {
        await using var db=factory.CreateDbContext();
        var member=await db.OrganizationMembers.SingleAsync(x=>x.Id==id);
        member.State=state;
        await db.SaveChangesAsync();
    }

    [Fact]
    public Task NewTasksBlockedButExistingWorkCompletesAndRecovers()=>Fixture(async factory=>
    {
        var store=new RacAgentTaskStore(factory);
        var original=await store.EnqueueAsync("rebeca","daniel","Synthetic backlog",default);
        await State(factory,"daniel","DRAINING");
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.EnqueueAsync("rebeca","daniel","New work",default));
        var claim=Assert.IsType<RacAgentTask>(await store.ClaimAsync("daniel",default));
        Assert.Equal(original.Id,claim.Id);
        Assert.True(await store.RenewAsync(claim.Id,"daniel",claim.LeaseId!.Value,default));
        await using(var db=factory.CreateDbContext())
        {
            var row=await db.AgentTasks.SingleAsync();
            row.LeaseUntilUtc=DateTimeOffset.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }
        Assert.Equal(1,await store.RecoverExpiredAsync(default));
        var retry=Assert.IsType<RacAgentTask>(await store.ClaimAsync("daniel",default));
        Assert.NotEqual(claim.LeaseId,retry.LeaseId);
        Assert.Equal(original.Id,retry.Id);
        Assert.Equal(RacTaskStatus.Completed,(await store.FinishAsync(retry.Id,"daniel",retry.LeaseId!.Value,true,default)).Status);
        foreach(var state in new[]{"PENDING_HOMOLOGATION","DEACTIVATED","registered","REGISTERED ","UNKNOWN"})
        {
            await State(factory,"daniel",state);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.EnqueueAsync("rebeca","daniel","Denied",default));
        }
        await State(factory,"daniel","REGISTERED");
        await State(factory,"rebeca","DRAINING");
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.EnqueueAsync("rebeca","daniel","Denied leader",default));
        await using(var db=factory.CreateDbContext())
        {
            Assert.Equal(1,await db.AgentTasks.CountAsync());
            Assert.Equal("Completed",(await db.AgentTasks.SingleAsync()).Status);
        }
    });

    [Fact]
    public Task DispatcherAndAnaRequestsDoNotGenerateNewWorkForDrainingMember()=>Fixture(async factory=>
    {
        await State(factory,"daniel","DRAINING");
        var now=DateTimeOffset.UtcNow;
        Assert.Equal(0,await new RacSpecialistDispatcher(factory,"daniel").DispatchAsync(now,default));
        await State(factory,"lucas","DRAINING");
        var store=new RacAnaReviewRequestStore(factory);
        var request=new RacAnaAdvisoryResult("RISK_REVIEW_REQUIRED",["review"],[Guid.NewGuid()]);
        Assert.Equal(0,await store.SaveAsync(request,now,default));
        await using(var db=factory.CreateDbContext())
        {
            Assert.False(await db.AgentMessages.AnyAsync());
            Assert.False(await db.AgentTasks.AnyAsync());
        }
        await State(factory,"lucas","REGISTERED");
        Assert.Equal(2,await store.SaveAsync(request,now,default));
        await State(factory,"lucas","DRAINING");
        Assert.Equal(0,await store.SaveAsync(request,now.AddSeconds(1),default));
        await using var check=factory.CreateDbContext();
        Assert.Equal(2,await check.AgentMessages.CountAsync());
        Assert.Equal(4,await check.AgentTasks.CountAsync());
    });

    [Fact]
    public Task ValidDiscoveryFinishesWithReportWithoutCreatingNewTaskForDrainingRecipient()=>Fixture(async factory=>
    {
        var store=new RacAgentTaskStore(factory);
        var task=await store.EnqueueAsync("rebeca","daniel","MARKET_DISCOVERY",default);
        var claim=Assert.IsType<RacAgentTask>(await store.ClaimAsync("daniel",default));
        await State(factory,"gabriel","DRAINING");
        var now=DateTimeOffset.UtcNow;
        var report=RacAgentCommunication.Create("daniel","rebeca",RacMessageKind.Report,JsonSerializer.Serialize(new {
            Mode="RESEARCH_ONLY",TradingAuthorized=false,TaskId=task.Id,ObservedUtc=now,
            CoverageStatus="RESEARCH_CANDIDATES_AVAILABLE",
            Candidates=new[]{new {Symbol="ABCUSDT",Rank=1,QuoteVolume24h=2000000m,SpreadPercent=0.1m,TradingAuthorized=false}}
        }),task.Id,now);
        var evidence=RebecaDanielReportReview.Review(new(task.Id,report.Id,"daniel",report.CreatedUtc,report.Content));
        Assert.Equal("RESEARCH_ONLY",evidence.Status);
        Assert.Equal("RESEARCH_CANDIDATES_AVAILABLE",evidence.CoverageStatus);
        await store.CompleteWithReportAsync(task.Id,"daniel",claim.LeaseId!.Value,report,default);
        await using var check=factory.CreateDbContext();
        Assert.Equal("Completed",(await check.AgentTasks.SingleAsync(x=>x.Id==task.Id)).Status);
        Assert.Equal(1,await check.AgentMessages.CountAsync());
        Assert.False(await check.AgentTasks.AnyAsync(x=>x.Specialist=="gabriel"));
    });

    [Fact]
    public Task AmbiguousTaskStatusOrLeaseCannotMasqueradeAsDrained()=>Fixture(async factory=>
    {
        var store=new RacAgentTaskStore(factory);
        var task=await store.EnqueueAsync("rebeca","daniel","Synthetic drain evidence",default);
        var reader=new RacOrganizationDrainReader(factory);
        foreach(var status in new[]{"CORRUPT","completed","Completed ","Failed "})
        {
            await using var db=factory.CreateDbContext();
            var row=await db.AgentTasks.SingleAsync(x=>x.Id==task.Id);
            row.Status=status;
            await db.SaveChangesAsync();
            var snapshot=await reader.ReadAsync("daniel",default);
            Assert.False(snapshot.Decision.EligibleForReview);
            Assert.Equal(1,snapshot.PendingTasks);
        }
        await using(var db=factory.CreateDbContext())
        {
            var row=await db.AgentTasks.SingleAsync(x=>x.Id==task.Id);
            row.Status="Completed";
            row.LeaseId=Guid.NewGuid();
            row.LeaseUntilUtc=DateTimeOffset.UtcNow.AddMinutes(1);
            await db.SaveChangesAsync();
        }
        Assert.False((await reader.ReadAsync("daniel",default)).Decision.EligibleForReview);
        await using(var db=factory.CreateDbContext())
        {
            var row=await db.AgentTasks.SingleAsync(x=>x.Id==task.Id);
            row.LeaseId=null;
            row.LeaseUntilUtc=null;
            await db.SaveChangesAsync();
        }
        var drained=await reader.ReadAsync("daniel",default);
        Assert.True(drained.Decision.EligibleForReview);
        Assert.False(drained.DeactivationAuthorized);
        Assert.False(drained.TradingAuthorized);
    });
}
