using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api.Services;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacPaperTraderMemorySqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task TwelvePaperTradersReadOnlyOwnMemoryAndFailClosedWithoutOrders()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_PAPER_TRADER_MEMORY_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=new RacDbContext(options);
            await db.Database.MigrateAsync();
            var now=DateTimeOffset.UtcNow;
            var ids=new Dictionary<string,(Guid Message,Guid Task)>();
            foreach(var agent in RacOrganization.InitialTradingAgents)
            {
                var id=Guid.NewGuid();
                var task=Guid.NewGuid();
                ids.Add(agent.Id,(id,task));
                db.AgentMessages.Add(new RacAgentMessageRecord { Id=id,CorrelationId=task,
                    Sender="ana",Recipient=agent.Id,Kind="Report",Content="Private synthetic data",
                    CreatedUtc=now });
                db.AgentTasks.Add(new RacAgentTaskRecord { Id=task,Leader="ana",Specialist=agent.Id,
                    Description="Synthetic paper memory",Status="Pending",UpdatedUtc=now });
            }
            db.AgentMessages.Add(new RacAgentMessageRecord { Id=Guid.NewGuid(),
                CorrelationId=Guid.NewGuid(),Sender="daniel",Recipient="rebeca",Kind="Report",
                Content="Unrelated research",CreatedUtc=now });
            await db.SaveChangesAsync();
            Assert.Equal(12,ids.Count);

            var reader=new RacIndividualMemoryReader(factory);
            var owner=new object();
            var memory=new RacPaperTraderMemoryAccess(owner,reader);
            await Assert.ThrowsAsync<ArgumentException>(()=>memory.ReadAsync(owner,"INVALID",100,default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                ()=>memory.ReadAsync(new object(),"BTCUSDT",100,default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                ()=>memory.ReadAsync(owner,"BTCUSDT",100,default));

            var members=await db.OrganizationMembers
                .Where(x=>x.Role=="PAPER_TRADING").ToListAsync();
            Assert.Equal(12,members.Count);
            foreach(var member in members) member.State="ACTIVE";
            var btc=members.Single(x=>x.Id=="market-btc");
            btc.Role="RISK";
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                ()=>memory.ReadAsync(owner,"BTCUSDT",100,default));
            btc.Role="PAPER_TRADING";
            await db.SaveChangesAsync();

            foreach(var symbol in RacMarketSymbols.Supported)
            {
                var agent=RacOrganization.InitialTradingAgents.Single(x=>x.Name+"USDT"==symbol);
                var snapshot=await memory.ReadAsync(owner,symbol,100,default);
                Assert.Equal(agent.Id,snapshot.MemberId);
                Assert.Equal(ids[agent.Id].Message,Assert.Single(snapshot.Messages).Id);
                Assert.Equal(ids[agent.Id].Task,Assert.Single(snapshot.Tasks).Id);
                Assert.All(snapshot.Messages,x=>Assert.True(x.Sender==agent.Id||x.Recipient==agent.Id));
            }
            var recoveredOwner=new object();
            var recovered=new RacPaperTraderMemoryAccess(recoveredOwner,new RacIndividualMemoryReader(factory));
            var snapshotAfterRecompose=await recovered.ReadAsync(recoveredOwner,"BTCUSDT",100,default);
            Assert.Equal(ids["market-btc"].Message,Assert.Single(snapshotAfterRecompose.Messages).Id);

            btc.State="PAUSED";
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                ()=>memory.ReadAsync(owner,"BTCUSDT",100,default));
            Assert.Equal(13,await db.AgentMessages.CountAsync());
            Assert.Equal(12,await db.AgentTasks.CountAsync());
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
