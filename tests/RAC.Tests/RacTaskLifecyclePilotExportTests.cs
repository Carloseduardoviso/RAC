using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacTaskLifecyclePilotExportTests
{
    private sealed class Fixture:IAsyncDisposable,IDbContextFactory<RacDbContext>
    {
        public string Name {get;}="RAC_TASK_LIFECYCLE_HISTORY_TEST_"+Guid.NewGuid().ToString("N");
        public RacDbContext CreateDbContext()=>new(new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database="+Name+
                ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Pooling=False").Options);
        public async ValueTask DisposeAsync()
        {
            await using var db=CreateDbContext();Assert.Equal(Name,db.Database.GetDbConnection().Database);
            await db.Database.EnsureDeletedAsync();Assert.False(await db.Database.CanConnectAsync());
        }
    }
    private sealed class InvalidFactory:IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_TASK_LIFECYCLE_HISTORY_TEST_invalid;Integrated Security=True").Options);
    }
    [Fact]
    public async Task ExportRejectsNonFixtureBeforeSql()
    {
        var exporter=new RacTaskLifecyclePilotExport(new InvalidFactory());
        await Assert.ThrowsAsync<InvalidOperationException>(()=>exporter.ExportAsync(DateTimeOffset.UtcNow,default));
        await Assert.ThrowsAsync<ArgumentException>(()=>exporter.ExportAsync(DateTimeOffset.Now.ToOffset(TimeSpan.FromHours(-4)),default));
        await Assert.ThrowsAsync<ArgumentException>(()=>exporter.ExportAsync(DateTimeOffset.UtcNow.AddDays(1),default));
    }
    [Fact]
    public async Task ActualPersistedTransitionsExportExactBoundedHistoricalBytes()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();
        await using(var db=f.CreateDbContext())await db.Database.MigrateAsync();
        var store=new RacAgentTaskStore(f,true);
        var exporter=new RacTaskLifecyclePilotExport(f);
        var empty=await exporter.ExportAsync(DateTimeOffset.UtcNow,default);
        var task=await store.EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
        var running=(await store.ClaimAsync("lucas",default))!;
        var claimAt=running.UpdatedUtc;
        var report=RacAgentCommunication.Create("lucas","ana",RacMessageKind.Report,"SYNTHETIC_PAYLOAD_NOT_EXPORTED",task.Id,DateTimeOffset.UtcNow);
        await store.CompleteWithReportAsync(task.Id,"lucas",running.LeaseId!.Value,report,default);
        var retryTask=await store.EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
        var initial=(await store.ClaimAsync("lucas",default))!;
        await using(var db=f.CreateDbContext())
        {
            var row=await db.AgentTasks.SingleAsync(x=>x.Id==retryTask.Id);
            row.LeaseUntilUtc=initial.UpdatedUtc.AddTicks(1);await db.SaveChangesAsync();
        }
        await Task.Delay(20);Assert.Equal(1,await store.RecoverExpiredAsync(default));
        var retry=(await store.ClaimAsync("lucas",default))!;
        await store.FinishAsync(retryTask.Id,"lucas",retry.LeaseId!.Value,false,default);
        var cutoff=DateTimeOffset.UtcNow;
        var claim=await exporter.ExportAsync(claimAt,default);
        var bytes=await exporter.ExportAsync(cutoff,default);
        Assert.Equal(bytes,await exporter.ExportAsync(cutoff,default));
        using(var e=JsonDocument.Parse(empty))Assert.Empty(e.RootElement.GetProperty("events").EnumerateArray());
        using(var e=JsonDocument.Parse(claim))Assert.Equal("Claimed",Assert.Single(e.RootElement.GetProperty("events").EnumerateArray()).GetProperty("kind").GetString());
        using var doc=JsonDocument.Parse(bytes);
        var root=doc.RootElement;
        Assert.Equal("RAC_DISPOSABLE_TASK_HISTORY_V1",root.GetProperty("schema").GetString());
        Assert.Equal("DISPOSABLE_LOCALDB_PILOT",root.GetProperty("scope").GetString());
        foreach(var name in new[]{"originVerified","activityVerified","movementInferred","executionAuthorized","tradingAuthorized"})
            Assert.False(root.GetProperty(name).GetBoolean());
        var events=root.GetProperty("events").EnumerateArray().ToArray();
        Assert.Equal(6,events.Length);
        Assert.All(events,e=>{Assert.Equal(5,e.EnumerateObject().Count());Assert.Equal("lucas",e.GetProperty("memberId").GetString());});
        Assert.Equal(new[]{"Claimed","Completed"},events.Where(e=>e.GetProperty("taskId").GetString()==task.Id.ToString("D")).Select(e=>e.GetProperty("kind").GetString()));
        Assert.Equal(new[]{"Claimed","LeaseExpired","Claimed","Failed"},events.Where(e=>e.GetProperty("taskId").GetString()==retryTask.Id.ToString("D")).Select(e=>e.GetProperty("kind").GetString()));
        var json=Encoding.UTF8.GetString(bytes);
        foreach(var forbidden in new[]{f.Name,"SYNTHETIC_PAYLOAD_NOT_EXPORTED","EXCHANGE_HEALTH","leaseId","leaseUntilUtc","description","Leader"})
            Assert.DoesNotContain(forbidden,json,StringComparison.OrdinalIgnoreCase);
        var output=Environment.GetEnvironmentVariable("RAC_TASK_HISTORY_EXPORT_FIXTURE");
        if(output is not null)
        {
            var dir=new DirectoryInfo(output);const string prefix="RAC_TASK_HISTORY_EXPORT_TEST_";
            Assert.True(dir.Exists&&dir.Name.StartsWith(prefix,StringComparison.Ordinal)&&Guid.TryParseExact(dir.Name[prefix.Length..],"N",out _));
            foreach(var (name,data) in new[]{("task-history.json",bytes),("task-history-claim.json",claim),("task-history-empty.json",empty)})
            {
                await using var file=new FileStream(Path.Combine(dir.FullName,name),FileMode.CreateNew,FileAccess.Write,FileShare.None);
                await file.WriteAsync(data);
            }
        }
    }
    [Fact]
    public async Task PersistedEventWithMismatchedRouteMetadataIsNotExported()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();
        await using(var db=f.CreateDbContext())await db.Database.MigrateAsync();
        var store=new RacAgentTaskStore(f,true);
        var task=await store.EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
        Assert.NotNull(await store.ClaimAsync("lucas",default));
        var cutoff=DateTimeOffset.UtcNow;
        var exporter=new RacTaskLifecyclePilotExport(f);
        var original=await exporter.ExportAsync(cutoff,default);
        foreach(var (leader,specialist,description) in new[]{
            ("Ana","lucas","EXCHANGE_HEALTH"),("ana ","lucas","EXCHANGE_HEALTH"),
            ("ana","Lucas","EXCHANGE_HEALTH"),("ana","lucas ","EXCHANGE_HEALTH"),
            ("ana","lucas","exchange_health"),("ana","lucas","EXCHANGE_HEALTH "),("ana","lucas","UNCLASSIFIED")})
        {
            await using(var db=f.CreateDbContext())
            {
                var row=await db.AgentTasks.SingleAsync(x=>x.Id==task.Id);
                row.Leader=leader;row.Specialist=specialist;row.Description=description;
                await db.SaveChangesAsync();
            }
            var ex=await Assert.ThrowsAsync<InvalidOperationException>(()=>exporter.ExportAsync(cutoff,default));
            Assert.Contains("scope",ex.Message);
        }
        await using(var db=f.CreateDbContext())
        {
            var row=await db.AgentTasks.SingleAsync(x=>x.Id==task.Id);
            row.Leader="ana";row.Specialist="lucas";row.Description="EXCHANGE_HEALTH";
            await db.SaveChangesAsync();
            Assert.Single(await db.TaskLifecycleEvents.ToArrayAsync());
        }
        Assert.Equal(original,await exporter.ExportAsync(cutoff,default));
    }

    [Fact]
    public async Task MissingPilotMigrationReturnsUnavailableRatherThanEmptyHistory()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();
        await using(var db=f.CreateDbContext())
            await db.GetService<IMigrator>().MigrateAsync("20261227000000_OrganizationDemandEvaluationEvidence");
        var ex=await Assert.ThrowsAsync<InvalidOperationException>(()=>
            new RacTaskLifecyclePilotExport(f).ExportAsync(DateTimeOffset.UtcNow,default));
        Assert.Contains("migration unavailable",ex.Message);
    }
}