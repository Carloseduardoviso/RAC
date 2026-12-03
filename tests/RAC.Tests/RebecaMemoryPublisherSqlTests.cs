using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
namespace RAC.Tests;
public sealed class RebecaMemoryPublisherSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }
    [Fact]
    public async Task MemoryOptInBlocksInactiveAndWrongRoleBeforePublication()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_REBECA_MEMORY_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        await using var db=new RacDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            var messages=new RacAgentMessageStore(factory);
            RebecaMarketAdvisoryPublisher Create()=>new(new RebecaMarketAdvisory(new RebecaMarketEvidenceReader(messages),new RebecaNewsCalendar()),messages,new RacIndividualMemoryReader(factory));
            var publisher=Create();
            var d=Guid.NewGuid();var g=Guid.NewGuid();var now=DateTimeOffset.UtcNow;
            Task<RebecaMarketAdvisoryPublication> Run()=>publisher.ReviewAndPublishAsync(d,g,now,TimeSpan.FromMinutes(15),default);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(Run);
            Assert.False(await db.AgentMessages.AnyAsync());
            var member=await db.OrganizationMembers.SingleAsync(x=>x.Id=="rebeca");
            member.State="ACTIVE";member.Role="RISK";await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(Run);
            Assert.False(await db.AgentMessages.AnyAsync());
            member.Role="RESEARCH";await db.SaveChangesAsync();
            // Only Rebeca's own messages and tasks belong in this preflight.
            var ownMessage=Guid.NewGuid();
            db.AgentMessages.AddRange(
                new RacAgentMessageRecord { Id=ownMessage, CorrelationId=Guid.NewGuid(),
                    Sender="daniel", Recipient="rebeca", Kind="Report", Content="Private Rebeca evidence",
                    CreatedUtc=now },
                new RacAgentMessageRecord { Id=Guid.NewGuid(), CorrelationId=Guid.NewGuid(),
                    Sender="miguel", Recipient="carlos", Kind="Report", Content="Other agent private evidence",
                    CreatedUtc=now });
            db.AgentTasks.Add(new RacAgentTaskRecord {Id=Guid.NewGuid(),Leader="rebeca",
                Specialist="daniel",Description="Rebeca private task",Status="Pending",UpdatedUtc=now});
            await db.SaveChangesAsync();
            var ownSnapshot=await new RacIndividualExecutorMemoryAccess(
                new RacCollectiveExecutorBoundary(publisher),new RacIndividualMemoryReader(factory))
                .ReadAsync(publisher,100,default);
            Assert.Equal("rebeca",ownSnapshot.MemberId);
            Assert.Contains(ownSnapshot.Messages,x=>x.Id==ownMessage);
            Assert.DoesNotContain(ownSnapshot.Messages,x=>x.Sender=="miguel");
            Assert.Single(ownSnapshot.Tasks);
            var first=await Run();
            Assert.False(first.TradingAuthorized);
            Assert.True(first.Published);
            publisher=Create();
            var repeated=await Run();
            Assert.False(repeated.Published);
            member.State="PAUSED";await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(Run);
            Assert.Equal(3,await db.AgentMessages.CountAsync());
            Assert.False(await db.Orders.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally {await db.Database.EnsureDeletedAsync();}
    }
}
