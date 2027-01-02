using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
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
            var migrations=db.Database.GetMigrations().ToArray();
            Assert.Equal(migrations,await db.Database.GetAppliedMigrationsAsync());
            Assert.Equal("20270102000000_TaskLifecycleHistory",migrations[^1]);
            Console.WriteLine("Fixture migrations: "+migrations.Length);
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
            Assert.False(await db.Database.CanConnectAsync());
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
        const string previous="20261227000000_OrganizationDemandEvaluationEvidence";
        const string current="20270102000000_TaskLifecycleHistory";
        await using(var db=f.CreateDbContext())
        {
            var migrator=db.GetService<IMigrator>();
            var initial=(await db.Database.GetAppliedMigrationsAsync()).ToArray();
            Assert.Equal(64,initial.Length);
            Assert.Equal(current,initial[^1]);
            Assert.Empty(await db.TaskLifecycleEvents.AsNoTracking().ToArrayAsync());
            await migrator.MigrateAsync(previous);
            var downgraded=(await db.Database.GetAppliedMigrationsAsync()).ToArray();
            Assert.Equal(63,downgraded.Length);
            Assert.Equal(previous,downgraded[^1]);
            Assert.Equal(initial[..63],downgraded);
            await migrator.MigrateAsync(current);
            var reapplied=(await db.Database.GetAppliedMigrationsAsync()).ToArray();
            Assert.Equal(64,reapplied.Length);
            Assert.Equal(current,reapplied[^1]);
            Assert.Equal(initial,reapplied);
            Assert.Empty(await db.TaskLifecycleEvents.AsNoTracking().ToArrayAsync());
        }
        var legacy=await f.Store(false).EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
        var legacyRunning=(await f.Store(false).ClaimAsync("lucas",default))!;
        await f.Store(false).FinishAsync(legacy.Id,"lucas",legacyRunning.LeaseId!.Value,true,default);
        Assert.Empty(await f.Events(legacy.Id));
        var task=await f.Store().EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
        await f.Store().ClaimAsync("lucas",default);
        var preserved=await f.Events(task.Id);
        Assert.Single(preserved);
        string[] applied;
        await using(var db=f.CreateDbContext())
        {
            applied=(await db.Database.GetAppliedMigrationsAsync()).ToArray();
            Assert.Equal(64,applied.Length);
            Assert.Equal(current,applied[^1]);
            Assert.Throws<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRaw(
                "UPDATE rac.TaskLifecycleEvents SET OccurredUtc=OccurredUtc WHERE TaskId={0}",task.Id));
            await Assert.ThrowsAnyAsync<Exception>(()=>db.GetService<IMigrator>().MigrateAsync(previous));
        }
        await using(var db=f.CreateDbContext())
            Assert.Equal(applied,(await db.Database.GetAppliedMigrationsAsync()).ToArray());
        Assert.Equal(preserved,await f.Events(task.Id));
    }
    [Fact]
    public async Task SQLInsertFailureRollsBackTaskReportAndEventTogether()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();await f.Setup();
        var task=await f.Store().EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
        var running=(await f.Store().ClaimAsync("lucas",default))!;
        var report=RacAgentCommunication.Create("lucas","ana",RacMessageKind.Report,"Synthetic rollback",task.Id,DateTimeOffset.UtcNow);
        await using(var db=f.CreateDbContext())
            await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER rac.TR_TaskLifecycleEvents_TestReject ON rac.TaskLifecycleEvents AFTER INSERT AS BEGIN SET NOCOUNT ON; THROW 51002, 'Synthetic rollback test.', 1; END;");
        await Assert.ThrowsAsync<DbUpdateException>(()=>f.Store().CompleteWithReportAsync(task.Id,"lucas",running.LeaseId!.Value,report,default));
        Assert.Single(await f.Events(task.Id));
        await using(var db=f.CreateDbContext())
        {
            Assert.Equal("Running",(await db.AgentTasks.SingleAsync()).Status);
            Assert.Empty(await db.AgentMessages.ToArrayAsync());
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER rac.TR_TaskLifecycleEvents_TestReject;");
        }
        await f.Store().CompleteWithReportAsync(task.Id,"lucas",running.LeaseId!.Value,report,default);
        Assert.Equal(new[]{Kind.Claimed,Kind.Completed},(await f.Events(task.Id)).Select(e=>e.EventKind));
    }

    [Fact]
    public async Task OptInDoesNotBackfillLegacyOrRecordUnknownRoutesAndRenewals()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var f=new Fixture();await f.Setup();
        var legacy=await f.Store(false).EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
        var running=(await f.Store(false).ClaimAsync("lucas",default))!;
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Store().FinishAsync(legacy.Id,"lucas",running.LeaseId!.Value,true,default));
        Assert.Empty(await f.Events(legacy.Id));
        await f.Store(false).FinishAsync(legacy.Id,"lucas",running.LeaseId!.Value,true,default);
        var unknown=await f.Store().EnqueueAsync("ana","lucas","synthetic unknown",default);
        var unknownRun=(await f.Store().ClaimAsync("lucas",default))!;
        await f.Store().FinishAsync(unknown.Id,"lucas",unknownRun.LeaseId!.Value,false,default);
        Assert.Empty(await f.Events(unknown.Id));
        var known=await f.Store().EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
        var knownRun=(await f.Store().ClaimAsync("lucas",default))!;
        Assert.True(await f.Store().RenewAsync(known.Id,"lucas",knownRun.LeaseId!.Value,default));
        Assert.Single(await f.Events(known.Id));
        await f.Store().FinishAsync(known.Id,"lucas",knownRun.LeaseId.Value,true,default);
        Assert.Equal(Kind.Completed,(await f.Events(known.Id))[1].EventKind);
    }

    [Fact]
    public async Task PopulatedSchema64BackupRestoresExactHistoryAndStillRefusesDestructiveDowngrade()
    {
        if(!OperatingSystem.IsWindows())return;
        const string previous="20261227000000_OrganizationDemandEvaluationEvidence";
        const string current="20270102000000_TaskLifecycleHistory";
        const string expectedInventory="CC549D4B81554852273F257E749E0B1C15F503A0C1EC5E96D3E2BD3462BB77DF";
        var directory=Directory.CreateTempSubdirectory("rac-task-history-backup-fixture-");
        var backup=Path.Combine(directory.FullName,"history.bak");
        var source=new Fixture();
        var target=new Fixture();
        string Q(string value)=>"N'"+value.Replace("'","''")+"'";
        static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
        static string FileDigest(string path)
        {
            using var input=File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(input));
        }
        try
        {
            // This connection is only for our two disposable GUID-named fixture databases.
            await using var sql=new SqlConnection(
                @"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Pooling=False");
            await sql.OpenAsync();
            async Task Execute(string statement)
            {
                await using var command=new SqlCommand(statement,sql){CommandTimeout=120};
                await command.ExecuteNonQueryAsync();
            }
            async Task<bool> Exists(string name)
            {
                await using var command=new SqlCommand("SELECT CASE WHEN DB_ID(@name) IS NULL THEN 0 ELSE 1 END",sql);
                command.Parameters.Add("@name",System.Data.SqlDbType.NVarChar,128).Value=name;
                return (await command.ExecuteScalarAsync()) switch { 0=>false, 1=>true, _=>throw new InvalidOperationException("Fixture identity check unavailable.") };
            }

            // Establish both fresh GUID identities before assuming ownership
            // and arranging cleanup; never remove a preexisting database.
            Assert.NotEqual(source.Name,target.Name);
            Assert.False(await Exists(source.Name));
            Assert.False(await Exists(target.Name));
            await using(source)
            await using(target)
            {
                await source.Setup();
                var legacy=await source.Store(false).EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
                var legacyRun=(await source.Store(false).ClaimAsync("lucas",default))!;
                Assert.Equal(legacy.Id,legacyRun.Id);
                await source.Store(false).FinishAsync(legacy.Id,"lucas",legacyRun.LeaseId!.Value,true,default);
                var task=await source.Store().EnqueueAsync("ana","lucas","EXCHANGE_HEALTH",default);
                var running=(await source.Store().ClaimAsync("lucas",default))!;
                Assert.Equal(task.Id,running.Id);
                var report=RacAgentCommunication.Create("lucas","ana",RacMessageKind.Report,
                    "Synthetic restored lifecycle receipt",task.Id,DateTimeOffset.UtcNow);
                await source.Store().CompleteWithReportAsync(task.Id,"lucas",running.LeaseId!.Value,report,default);

                async Task<byte[]> Snapshot(Fixture fixture)
                {
                    await using var db=fixture.CreateDbContext();
                    var migrations=(await db.Database.GetAppliedMigrationsAsync()).ToArray();
                    Assert.Equal(64,migrations.Length);
                    Assert.Equal(current,migrations[^1]);
                    Assert.Equal(db.Database.GetMigrations().ToArray(),migrations);
                    Assert.Equal(expectedInventory,Digest(Encoding.UTF8.GetBytes(string.Join("\n",migrations))));
                    Assert.False(db.Database.HasPendingModelChanges());
                    var tasks=await db.AgentTasks.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync();
                    Assert.Equal(2,tasks.Length);
                    Assert.Contains(tasks,x=>x.Id==legacy.Id);
                    Assert.Contains(tasks,x=>x.Id==task.Id);
                    Assert.All(tasks,x=>
                    {
                        Assert.Equal("Completed",x.Status);
                        Assert.Equal(1,x.Attempts);
                        Assert.Null(x.LeaseId);
                        Assert.Null(x.LeaseUntilUtc);
                    });
                    var receipts=await db.AgentMessages.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync();
                    var receipt=Assert.Single(receipts);
                    Assert.Equal(report.Id,receipt.Id);
                    Assert.Equal(task.Id,receipt.CorrelationId);
                    Assert.Equal(report.Sender,receipt.Sender);
                    Assert.Equal(report.Recipient,receipt.Recipient);
                    Assert.Equal(report.Kind.ToString(),receipt.Kind);
                    Assert.Equal(report.Content,receipt.Content);
                    Assert.Equal(report.CreatedUtc,receipt.CreatedUtc);
                    var raw=await db.TaskLifecycleEvents.AsNoTracking().OrderBy(x=>x.Attempt)
                        .ThenBy(x=>x.EventKind).ToArrayAsync();
                    Assert.Equal(2,raw.Length);
                    Assert.All(raw,x=>Assert.Equal(task.Id,x.TaskId)); // no history backfill for legacy task
                    var history=Restore(task.Id,"lucas",raw.Select(x=>
                        new Event(x.TaskId,x.MemberId,x.Attempt,x.EventKind,x.OccurredUtc)).ToArray());
                    Assert.Equal(new[]{Kind.Claimed,Kind.Completed},history.Events.Select(x=>x.EventKind));
                    Assert.False(history.OriginVerified);
                    Assert.False(history.ActivityVerified);
                    Assert.False(history.MovementInferred);
                    Assert.False(history.ExecutionAuthorized);
                    Assert.False(history.TradingAuthorized);
                    Assert.Empty(await db.Orders.AsNoTracking().ToArrayAsync());
                    Assert.Empty(await db.TestnetOrders.AsNoTracking().ToArrayAsync());
                    Assert.Empty(await db.PaperAccounts.AsNoTracking().ToArrayAsync());
                    // Canonical comparison of the exact fixture data, including
                    // rowversions/receipt/timestamps; no operational data exported.
                    return JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        Migrations=migrations,
                        Tasks=tasks.Select(x=>new{x.Id,x.Leader,x.Specialist,x.Description,x.Status,x.Attempts,
                            x.UpdatedUtc,x.LeaseId,x.LeaseUntilUtc,x.Version}),
                        Receipts=receipts.Select(x=>new{x.Id,x.CorrelationId,x.Sender,x.Recipient,x.Kind,x.Content,x.CreatedUtc}),
                        Events=history.Events
                    });
                }

                var original=await Snapshot(source);
                var originalDigest=Digest(original);
                await Execute($"BACKUP DATABASE [{source.Name}] TO DISK={Q(backup)} WITH INIT, COPY_ONLY, CHECKSUM");
                await Execute($"RESTORE VERIFYONLY FROM DISK={Q(backup)} WITH CHECKSUM");
                var backupDigest=FileDigest(backup);
                var moves=new List<string>();
                await using(var command=new SqlCommand($"RESTORE FILELISTONLY FROM DISK={Q(backup)}",sql))
                await using(var reader=await command.ExecuteReaderAsync())
                {
                    while(await reader.ReadAsync())
                        moves.Add("MOVE "+Q(reader.GetString(0))+" TO "+
                            Q(Path.Combine(directory.FullName,$"restored-{moves.Count}.db")));
                }
                Assert.True(moves.Count>=2);
                Assert.False(await Exists(target.Name));
                await Execute($"RESTORE DATABASE [{target.Name}] FROM DISK={Q(backup)} WITH CHECKSUM, RECOVERY, {string.Join(", ",moves)}");
                await Execute($"DBCC CHECKDB([{target.Name}]) WITH NO_INFOMSGS, ALL_ERRORMSGS");
                Assert.True(await Exists(target.Name));
                var recovered=await Snapshot(target);
                Assert.Equal(original,recovered);
                Assert.Equal(originalDigest,Digest(recovered));

                // A populated restored fixture must reject the specific
                // append-only and downgrade guards without losing history.
                await using(var db=target.CreateDbContext())
                {
                    var update=await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync(
                        "UPDATE rac.TaskLifecycleEvents SET OccurredUtc=OccurredUtc WHERE TaskId={0}",task.Id));
                    Assert.Contains(update.Errors.Cast<SqlError>(),e=>e.Number==51000&&
                        e.Message.Contains("Task lifecycle history is append-only.",StringComparison.Ordinal));
                    var downgrade=await Assert.ThrowsAsync<SqlException>(()=>db.GetService<IMigrator>().MigrateAsync(previous));
                    Assert.Contains(downgrade.Errors.Cast<SqlError>(),e=>e.Number==51000&&
                        e.Message.Contains("Task lifecycle history cannot be discarded.",StringComparison.Ordinal));
                }
                Assert.Equal(original,await Snapshot(target));
                Assert.Equal(original,await Snapshot(source));
                Assert.Equal(backupDigest,FileDigest(backup));
            }
            Assert.False(await Exists(source.Name));
            Assert.False(await Exists(target.Name));
        }
        finally
        {
            directory.Delete(true);
            Assert.False(Directory.Exists(directory.FullName));
        }
    }

    private sealed class InvalidNameFactory:IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_TASK_LIFECYCLE_HISTORY_TEST_invalid;Integrated Security=True").Options);
    }

    [Fact]
    public async Task OptInRejectsNonGuidDatabaseNameBeforeAnySqlOperation()
    {
        var store=new RacAgentTaskStore(new InvalidNameFactory(),true);
        var ex=await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ClaimAsync("lucas",default));
        Assert.Contains("uniquely named disposable LocalDB database",ex.Message);
    }
}