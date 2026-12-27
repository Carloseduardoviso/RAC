using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacLeadershipPerformanceReaderSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task TaskEvidenceDistinguishesCompletedReportedFailedAndUnreviewed()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_LEADER_PERFORMANCE_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=factory.CreateDbContext();
            await db.Database.MigrateAsync();
            var end=DateTimeOffset.UtcNow.AddMinutes(-1);
            var start=end.AddDays(-1);
            var completed=Guid.NewGuid();
            RacAgentTaskRecord TaskRow(Guid id,string leader,string specialist,string state,DateTimeOffset at)
            {
                // Historical fixture obeys actual lifecycle rules, including expired Running
                // still counted open until recovery; no real executor invoked.
                var task=RacTaskLifecycle.Create(leader,specialist,"MARKET_DISCOVERY",state=="Pending"?at:at.AddMinutes(-2));
                if(state!="Pending")
                {
                    task=RacTaskLifecycle.Start(task,specialist,state=="Running"?at:at.AddMinutes(-1));
                    if(state!="Running")task=RacTaskLifecycle.Finish(task,specialist,task.LeaseId!.Value,state=="Completed",at);
                }
                return new(){Id=id,Leader=task.Leader,Specialist=task.Specialist,Description=task.Description,
                    Status=task.Status.ToString(),Attempts=task.Attempts,UpdatedUtc=task.UpdatedUtc,
                    LeaseId=task.LeaseId,LeaseUntilUtc=task.LeaseUntilUtc};
            }
            db.AgentTasks.AddRange(
                TaskRow(completed,"rebeca","daniel","Completed",start.AddHours(1)),
                TaskRow(Guid.NewGuid(),"rebeca","gabriel","Completed",start.AddHours(2)),
                TaskRow(Guid.NewGuid(),"rebeca","daniel","Failed",start.AddHours(3)),
                TaskRow(Guid.NewGuid(),"rebeca","gabriel","Running",start.AddHours(4)),
                TaskRow(Guid.NewGuid(),"rebeca","daniel","Pending",start.AddHours(5)),
                TaskRow(Guid.NewGuid(),"rebeca","daniel","Completed",start.AddDays(-1)),
                TaskRow(Guid.NewGuid(),"carlos","rafael","Completed",start.AddHours(6)));
            db.AgentMessages.Add(new RacAgentMessageRecord{Id=Guid.NewGuid(),CorrelationId=completed,Sender="daniel",
                Recipient="rebeca",Kind="Report",Content="Reported, not approved",CreatedUtc=start.AddHours(1)});
            await db.SaveChangesAsync();
            var reader=new RacLeadershipPerformanceReader(factory);
            var first=await reader.ReadTaskEvidenceAsync("rebeca",start,end,default);
            Assert.Equal(5,first.TaskCount);
            Assert.Equal(2,first.Completed);
            Assert.Equal(1,first.CompletedWithReport);
            Assert.Equal(1,first.Failed);
            Assert.Equal(2,first.Open);
            Assert.Null(first.AcceptedDeliveries);
            Assert.Null(first.ActualComputeCost);
            Assert.False(first.TradingAuthorized);
            Assert.False(first.PromotionAuthorized);
            Assert.Equal(first.EvidenceSha256,(await reader.ReadTaskEvidenceAsync("rebeca",start,end,default)).EvidenceSha256);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadTaskEvidenceAsync("daniel",start,end,default));
            db.AgentTasks.Add(TaskRow(Guid.NewGuid(),"rebeca","daniel","Failed",start.AddHours(7)));
            await db.SaveChangesAsync();
            Assert.NotEqual(first.EvidenceSha256,(await reader.ReadTaskEvidenceAsync("rebeca",start,end,default)).EvidenceSha256);
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="rafael",Description="Synthetic invalid route",Status="Completed",Attempts=1,UpdatedUtc=start.AddHours(8)});
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadTaskEvidenceAsync("rebeca",start,end,default));
            Assert.False(await db.Orders.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var cleanup=factory.CreateDbContext();
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [Theory]
    [InlineData("completed-without-attempt")]
    [InlineData("failed-without-attempt")]
    [InlineData("pending-exhausted")]
    [InlineData("running-without-lease")]
    [InlineData("running-without-attempt")]
    [InlineData("running-noncanonical-lease-offset")]
    [InlineData("pending-with-partial-lease")]
    [InlineData("running-with-empty-lease")]
    [InlineData("running-lease-before-update")]
    [InlineData("terminal-with-lease")]
    [InlineData("attempts-over-cap")]
    [InlineData("noncanonical-update-offset")]
    [InlineData("default-report-time")]
    [InlineData("noncanonical-report-offset")]
    public async Task Invalid_lifecycle_metadata_never_qualifies_task_evidence(string fault)
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_LEADER_PERFORMANCE_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True;Pooling=false").Options;
        var factory=new Factory(options);
        try
        {
            var at=new DateTimeOffset(2020,1,9,12,0,0,TimeSpan.Zero);
            var row=new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",Description="SYNTHETIC_METADATA",
                Status="Completed",Attempts=1,UpdatedUtc=at};
            RacAgentMessageRecord? report=null;
            switch(fault)
            {
                case "completed-without-attempt":row.Attempts=0;break;
                case "failed-without-attempt":row.Status="Failed";row.Attempts=0;break;
                case "pending-exhausted":row.Status="Pending";row.Attempts=RacTaskLifecycle.MaxAttempts;break;
                case "running-without-lease":row.Status="Running";break;
                case "running-without-attempt":row.Status="Running";row.Attempts=0;row.LeaseId=Guid.NewGuid();row.LeaseUntilUtc=at.AddMinutes(5);break;
                case "running-noncanonical-lease-offset":row.Status="Running";row.LeaseId=Guid.NewGuid();row.LeaseUntilUtc=at.AddMinutes(5).ToOffset(TimeSpan.FromHours(-4));break;
                case "pending-with-partial-lease":row.Status="Pending";row.LeaseId=Guid.NewGuid();break;
                case "running-with-empty-lease":row.Status="Running";row.LeaseId=Guid.Empty;row.LeaseUntilUtc=at.AddMinutes(5);break;
                case "running-lease-before-update":row.Status="Running";row.LeaseId=Guid.NewGuid();row.LeaseUntilUtc=at;break;
                case "terminal-with-lease":row.LeaseId=Guid.NewGuid();row.LeaseUntilUtc=at.AddMinutes(5);break;
                case "attempts-over-cap":row.Attempts=RacTaskLifecycle.MaxAttempts+1;break;
                case "noncanonical-update-offset":row.UpdatedUtc=at.ToOffset(TimeSpan.FromHours(-4));break;
                case "default-report-time":
                case "noncanonical-report-offset":
                    report=new(){Id=Guid.NewGuid(),CorrelationId=row.Id,Sender="daniel",Recipient="rebeca",Kind="Report",
                        Content="SYNTHETIC_REPORT",CreatedUtc=fault=="default-report-time"?default:at.ToOffset(TimeSpan.FromHours(-4))};
                    break;
                default:throw new ArgumentOutOfRangeException(nameof(fault));
            }
            await using(var db=factory.CreateDbContext())
            {
                await db.Database.MigrateAsync();db.AgentTasks.Add(row);
                if(report is not null)db.AgentMessages.Add(report);
                await db.SaveChangesAsync();
            }
            var reader=new RacLeadershipPerformanceReader(factory);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadTaskEvidenceAsync("rebeca",at.AddDays(-1),at.AddDays(1),default));
            await using var check=factory.CreateDbContext();
            Assert.Equal(1,await check.AgentTasks.CountAsync());Assert.Equal(report is null?0:1,await check.AgentMessages.CountAsync());
            Assert.False(await check.Orders.AnyAsync());Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var cleanup=factory.CreateDbContext();await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task Evidence_accepts_valid_recovery_and_retry_boundaries_without_recovery_mutation()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_LEADER_PERFORMANCE_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True;Pooling=false").Options;
        var factory=new Factory(options);
        try
        {
            var at=new DateTimeOffset(2020,1,9,12,0,0,TimeSpan.Zero);
            var first=RacTaskLifecycle.Create("rebeca","daniel","MARKET_DISCOVERY",at);
            first=RacTaskLifecycle.Start(first,"daniel",at);
            first=RacTaskLifecycle.RecoverExpired(first,at.AddMinutes(5));
            first=RacTaskLifecycle.Start(first,"daniel",at.AddMinutes(5));
            first=RacTaskLifecycle.RecoverExpired(first,at.AddMinutes(10));
            Assert.Equal(2,first.Attempts);
            var running=RacTaskLifecycle.Start(first with {Id=Guid.NewGuid()},"daniel",at.AddMinutes(10));
            var failed=RacTaskLifecycle.RecoverExpired(running with {Id=Guid.NewGuid()},at.AddMinutes(15));
            var completed=RacTaskLifecycle.Finish(running with {Id=Guid.NewGuid()},"daniel",running.LeaseId!.Value,true,at.AddMinutes(11));
            await using(var db=factory.CreateDbContext())
            {
                await db.Database.MigrateAsync();
                db.AgentTasks.AddRange(new[]{first,running,failed,completed}.Select(task=>new RacAgentTaskRecord
                {
                    Id=task.Id,Leader=task.Leader,Specialist=task.Specialist,Description=task.Description,
                    Status=task.Status.ToString(),Attempts=task.Attempts,UpdatedUtc=task.UpdatedUtc,
                    LeaseId=task.LeaseId,LeaseUntilUtc=task.LeaseUntilUtc
                }));
                await db.SaveChangesAsync();
            }
            var evidence=await new RacLeadershipPerformanceReader(factory).ReadTaskEvidenceAsync("rebeca",at.AddDays(-1),at.AddDays(1),default);
            Assert.Equal(4,evidence.TaskCount);Assert.Equal(2,evidence.Open);Assert.Equal(1,evidence.Completed);Assert.Equal(1,evidence.Failed);
            Assert.Equal(0,evidence.CompletedWithReport);
            Assert.Null(evidence.AcceptedDeliveries);Assert.Null(evidence.ActualComputeCost);
            Assert.False(evidence.PromotionAuthorized);Assert.False(evidence.TradingAuthorized);
            await using var check=factory.CreateDbContext();
            var persisted=await check.AgentTasks.AsNoTracking().SingleAsync(x=>x.Id==running.Id);
            Assert.Equal("Running",persisted.Status);Assert.Equal(3,persisted.Attempts);Assert.Equal(running.LeaseId,persisted.LeaseId);
            Assert.False(await check.Orders.AnyAsync());Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var cleanup=factory.CreateDbContext();await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
