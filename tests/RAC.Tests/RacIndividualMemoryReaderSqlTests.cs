using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacIndividualMemoryReaderSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [Fact]
    public async Task ReadsOnlyMemberHistoryAndRecoversAcrossInstances()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_MEMORY_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            var now=DateTimeOffset.UtcNow;
            var sent=Guid.NewGuid();
            var received=Guid.NewGuid();
            var correlation=Guid.NewGuid();
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                db.AgentMessages.AddRange(
                    new RacAgentMessageRecord{Id=sent,CorrelationId=correlation,Sender="daniel",Recipient="rebeca",Kind="Report",Content="Synthetic report",CreatedUtc=now},
                    new RacAgentMessageRecord{Id=received,CorrelationId=correlation,Sender="rebeca",Recipient="daniel",Kind="Task",Content="Synthetic task",CreatedUtc=now.AddMinutes(-1)},
                    new RacAgentMessageRecord{Id=Guid.NewGuid(),CorrelationId=Guid.NewGuid(),Sender="carlos",Recipient="ana",Kind="Report",Content="Unrelated",CreatedUtc=now.AddMinutes(1)});
                db.AgentTasks.AddRange(
                    new RacAgentTaskRecord{Id=correlation,Leader="rebeca",Specialist="daniel",Description="Synthetic",Status="Completed",Attempts=1,UpdatedUtc=now},
                    new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="carlos",Specialist="miguel",Description="Unrelated",Status="Pending",UpdatedUtc=now});
                await db.SaveChangesAsync();
            }
            var reader=new RacIndividualMemoryReader(factory);
            var entries=await reader.ReadAsync("daniel",10,default);
            var task=Assert.Single(await reader.ReadTasksAsync("daniel",10,default));
            Assert.Equal(correlation,task.Id);
            Assert.Equal("Completed",task.Status);
            Assert.Equal(1,task.Attempts);
            Assert.Equal(task,Assert.Single(await reader.ReadTasksAsync("rebeca",10,default)));
            Assert.Equal(task,Assert.Single(await new RacIndividualMemoryReader(new Factory(options)).ReadTasksAsync("daniel",10,default)));
            await Assert.ThrowsAsync<ArgumentException>(()=>reader.ReadTasksAsync("unknown",10,default));
            Assert.Equal(new[]{sent,received},entries.Select(x=>x.Id));
            Assert.All(entries,x=>Assert.Equal(correlation,x.CorrelationId));
            Assert.Equal(sent,Assert.Single(await reader.ReadAsync("daniel",1,default)).Id);
            Assert.Equal(entries.ToArray(),(await new RacIndividualMemoryReader(new Factory(options)).ReadAsync("daniel",10,default)).ToArray());
            await Assert.ThrowsAsync<ArgumentException>(()=>reader.ReadAsync("unknown",10,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>reader.ReadAsync("daniel",0,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>reader.ReadAsync("daniel",501,default));
            var snapshot=await reader.ReadSnapshotAsync("daniel",10,default);
            Assert.Equal("daniel",snapshot.MemberId);
            Assert.Equal(entries.ToArray(),snapshot.Messages.ToArray());
            Assert.Equal(task,Assert.Single(snapshot.Tasks));
            var recovered=await new RacIndividualMemoryReader(new Factory(options)).ReadSnapshotAsync("daniel",10,default);
            Assert.Equal(snapshot.Messages.ToArray(),recovered.Messages.ToArray());
            Assert.Equal(snapshot.Tasks.ToArray(),recovered.Tasks.ToArray());
            Assert.Single((await reader.ReadSnapshotAsync("daniel",1,default)).Messages);
            await Assert.ThrowsAsync<ArgumentException>(()=>reader.ReadSnapshotAsync("unknown",10,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>reader.ReadSnapshotAsync("daniel",501,default));
            await Assert.ThrowsAsync<OperationCanceledException>(()=>reader.ReadSnapshotAsync("daniel",10,new CancellationToken(true)));
            await using var check=new RacDbContext(options);
            Assert.Equal(3,await check.AgentMessages.CountAsync());
            Assert.Empty(await check.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}