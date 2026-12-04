using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacSpecialistExecutorMemorySqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    private static object Create(string name,Factory factory,RacIndividualMemoryReader memory)
    {
        var tasks=new RacAgentTaskStore(factory);
        return name switch
        {
            "daniel"=>new DanielTaskExecutor(factory,null!,tasks,null!,null!,memory),
            "gabriel"=>new GabrielTaskExecutor(tasks,null!,null!,_=>Task.FromResult(""),null,memory),
            "rafael"=>new RafaelTaskExecutor(tasks,null!,null!,null!,null!,TimeSpan.FromMinutes(2),0.01m,memory),
            "samuel"=>new SamuelTaskExecutor(tasks,null!,null!,(_,_)=>Task.FromResult<SamuelDepthSnapshot>(null!),"BTCUSDT",[1m],0.1m,1m,1m,memory),
            "miguel"=>new MiguelTaskExecutor(tasks,null!,null!,null!,0.01m,0.000001m,TimeSpan.FromMinutes(2),memory),
            "lucas"=>new LucasTaskExecutor(tasks,null!,null!,_=>Task.FromResult<LucasConnectivitySnapshot>(null!),memory),
            _=>throw new ArgumentException("Unexpected specialist.")
        };
    }

    private static Task<bool> Execute(object executor,CancellationToken ct) => executor switch
    {
        DanielTaskExecutor e=>e.ExecuteNextAsync(ct),
        GabrielTaskExecutor e=>e.ExecuteNextAsync(ct),
        RafaelTaskExecutor e=>e.ExecuteNextAsync(ct),
        SamuelTaskExecutor e=>e.ExecuteNextAsync(ct),
        MiguelTaskExecutor e=>e.ExecuteNextAsync(ct),
        LucasTaskExecutor e=>e.ExecuteNextAsync(ct),
        _=>throw new ArgumentException("Unknown executor.")
    };

    [Theory]
    [InlineData("daniel")]
    [InlineData("gabriel")]
    [InlineData("rafael")]
    [InlineData("samuel")]
    [InlineData("miguel")]
    [InlineData("lucas")]
    public async Task OptionalMemoryIsLimitedToActiveExactRoleAndFailsBeforeClaim(string specialist)
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_SPECIALIST_MEMORY_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=new RacDbContext(options);
            await db.Database.MigrateAsync();
            var member=await db.OrganizationMembers.SingleAsync(x=>x.Id==specialist);
            var leader=RacOrganization.Specialists.Single(x=>x.Id==specialist).ReportsTo!;
            var now=DateTimeOffset.UtcNow;
            var ownMessage=Guid.NewGuid();
            var ownTask=Guid.NewGuid();
            db.AgentMessages.AddRange(
                new RacAgentMessageRecord { Id=ownMessage,CorrelationId=ownTask,Sender=leader,
                    Recipient=specialist,Kind="Task",Content="Private synthetic evidence",CreatedUtc=now },
                new RacAgentMessageRecord { Id=Guid.NewGuid(),CorrelationId=Guid.NewGuid(),
                    Sender="ana",Recipient="rebeca",Kind="Report",Content="Other private evidence",CreatedUtc=now });
            db.AgentTasks.AddRange(
                new RacAgentTaskRecord { Id=ownTask,Leader=leader,Specialist=specialist,
                    Description="Synthetic memory gate",Status="Pending",UpdatedUtc=now },
                new RacAgentTaskRecord { Id=Guid.NewGuid(),Leader="carlos",Specialist="market-btc",
                    Description="Unrelated task",Status="Pending",UpdatedUtc=now });
            await db.SaveChangesAsync();

            var memory=new RacIndividualMemoryReader(factory);
            var executor=Create(specialist,factory,memory);
            var access=new RacSpecialistExecutorMemoryAccess(executor,memory);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                ()=>access.ReadAsync(executor,100,default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>Execute(executor,default));

            member.State="ACTIVE";
            member.Role="PAPER_TRADING";
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>Execute(executor,default));

            member.Role=RacOrganization.Specialists.Single(x=>x.Id==specialist).Role;
            await db.SaveChangesAsync();
            var snapshot=await access.ReadAsync(executor,100,default);
            Assert.Equal(specialist,snapshot.MemberId);
            Assert.Equal(ownMessage,Assert.Single(snapshot.Messages).Id);
            Assert.Equal(ownTask,Assert.Single(snapshot.Tasks).Id);
            Assert.DoesNotContain(snapshot.Messages,x=>x.Sender=="ana" && x.Recipient=="rebeca");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                ()=>access.ReadAsync(new object(),100,default));

            var recomposed=Create(specialist,factory,new RacIndividualMemoryReader(factory));
            var recovered=await new RacSpecialistExecutorMemoryAccess(
                recomposed,new RacIndividualMemoryReader(factory)).ReadAsync(recomposed,100,default);
            Assert.Equal(snapshot.Messages.ToArray(),recovered.Messages.ToArray());
            Assert.Equal(snapshot.Tasks.ToArray(),recovered.Tasks.ToArray());

            member.State="PAUSED";
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>Execute(executor,default));
            Assert.Equal("Pending",(await db.AgentTasks.SingleAsync(x=>x.Id==ownTask)).Status);
            Assert.Equal(2,await db.AgentMessages.CountAsync());
            Assert.False(await db.Orders.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
