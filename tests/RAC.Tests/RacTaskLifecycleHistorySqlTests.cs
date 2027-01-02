using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Application;
using RAC.Infrastructure;
using static RAC.Application.RacTaskLifecycleHistory;

namespace RAC.Tests;

public sealed class RacTaskLifecycleHistorySqlTests
{
    private sealed class Fixture:IAsyncDisposable,IDbContextFactory<RacDbContext>
    {
        public string Name {get;}="RAC_TASK_LIFECYCLE_HISTORY_TEST_"+Guid.NewGuid().ToString("N");
        public RacDbContext CreateDbContext()=>new(new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database="+Name+
                ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Pooling=False").Options);
        public RacAgentTaskStore Store(bool enabled=true)=>new(this,enabled);
        public async Task Setup()
        {
            await using var db=CreateDbContext();
            await db.Database.MigrateAsync();
            Assert.False(db.Database.HasPendingModelChanges());
        }
        public async Task<Event[]> Events(Guid id)
        {
            await using var db=CreateDbContext();
            var rows=await db.TaskLifecycleEvents.AsNoTracking().Where(e=>e.TaskId==id)
                .OrderBy(e=>e.Attempt).ThenBy(e=>e.EventKind).ToArrayAsync();
            return rows.Select(e=>new Event(e.TaskId,e.MemberId,e.Attempt,e.EventKind,e.OccurredUtc)).ToArray();
        }
        public async ValueTask DisposeAsync()
        {
            await using var db=CreateDbContext();
            Assert.StartsWith("RAC_TASK_LIFECYCLE_HISTORY_TEST_",db.Database.GetDbConnection().Database);
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task ConcurrentClaimAndAtomicReportCompletePersistOneHistoryAfterReopen()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();await f.Setup();
        var task=await f.Store().EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
        var claims=await Task.WhenAll(Enumerable.Range(0,8).Select(_=>f.Store().ClaimAsync("lucas",default)));
        var running=Assert.Single(claims,x=>x is not null)!;
        Assert.Equal(task.Id,running.Id);
        Assert.Equal(Kind.Claimed,Assert.Single(await f.Events(task.Id)).EventKind);
        var report=RacAgentCommunication.Create("lucas","ana",RacMessageKind.Report,"Synthetic connectivity report",task.Id,DateTimeOffset.UtcNow);
        await f.Store().CompleteWithReportAsync(task.Id,"lucas",running.LeaseId!.Value,report,default);
        var history=Restore(task.Id,"lucas",await f.Events(task.Id));
        Assert.Equal(new[]{Kind.Claimed,Kind.Completed},history.Events.Select(e=>e.EventKind));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Store().CompleteWithReportAsync(task.Id,"lucas",running.LeaseId.Value,report,default));
        Assert.Equal(history.Events.ToArray(),await f.Events(task.Id));
        await using var db=f.CreateDbContext();
        Assert.Equal("Completed",(await db.AgentTasks.SingleAsync()).Status);
        Assert.Equal(1,await db.AgentMessages.CountAsync());
        Assert.Empty(await db.TestnetOrders.ToArrayAsync());
    }

    [Fact]
    public async Task ReportMismatchRollsBackAndExpirationRequiresNewAttempt()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();await f.Setup();
        var task=await f.Store().EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
        var running=(await f.Store().ClaimAsync("lucas",default))!;
        var wrong=RacAgentCommunication.Create("lucas","ana",RacMessageKind.Report,"Wrong fixture",Guid.NewGuid(),DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Store().CompleteWithReportAsync(task.Id,"lucas",running.LeaseId!.Value,wrong,default));
        Assert.Single(await f.Events(task.Id));
        await using(var db=f.CreateDbContext())
        {
            var row=await db.AgentTasks.SingleAsync();Assert.Equal("Running",row.Status);
            Assert.Empty(await db.AgentMessages.ToArrayAsync());
            row.LeaseUntilUtc=running.UpdatedUtc.AddTicks(1);await db.SaveChangesAsync();
        }
        await Task.Delay(20);
        Assert.Equal(1,await f.Store().RecoverExpiredAsync(default));
        var retry=(await f.Store().ClaimAsync("lucas",default))!;
        Assert.Equal(2,retry.Attempts);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Store().FinishAsync(task.Id,"lucas",running.LeaseId!.Value,true,default));
        await f.Store().FinishAsync(task.Id,"lucas",retry.LeaseId!.Value,false,default);
        var history=Restore(task.Id,"lucas",await f.Events(task.Id));
        Assert.Equal(new[]{Kind.Claimed,Kind.LeaseExpired,Kind.Claimed,Kind.Failed},history.Events.Select(e=>e.EventKind));
        Assert.Equal(new[]{1,1,2,2},history.Events.Select(e=>e.Attempt));
    }

    [Fact]
    public async Task MigrationEmptyDowngradeAndDefaultOffThenAppendOnlyProtection()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();await f.Setup();
        await using(var db=f.CreateDbContext())
        {
            var migrator=db.GetService<IMigrator>();
            await migrator.MigrateAsync("20261227000000_OrganizationDemandEvaluationEvidence");
            await migrator.MigrateAsync();
        }
        var legacy=await f.Store(false).EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
        var legacyRunning=(await f.Store(false).ClaimAsync("lucas",default))!;
        await f.Store(false).FinishAsync(legacy.Id,"lucas",legacyRunning.LeaseId!.Value,true,default);
        Assert.Empty(await f.Events(legacy.Id));
        var task=await f.Store().EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
        await f.Store().ClaimAsync("lucas",default);
        await using(var db=f.CreateDbContext())
        {
            Assert.Throws<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRaw(
                "UPDATE rac.TaskLifecycleEvents SET OccurredUtc=OccurredUtc WHERE TaskId={0}",task.Id));
            await Assert.ThrowsAnyAsync<Exception>(()=>db.GetService<IMigrator>().MigrateAsync("20261227000000_OrganizationDemandEvaluationEvidence"));
        }
        Assert.Single(await f.Events(task.Id));
    }
}