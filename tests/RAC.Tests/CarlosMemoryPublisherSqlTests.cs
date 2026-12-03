using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class CarlosMemoryPublisherSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task MemoryOptInRejectsInactiveAndWrongRoleBeforeAnyFinancialPublication()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_CARLOS_MEMORY_"+
            Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        await using var db=new RacDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            var messages=new RacAgentMessageStore(factory);
            CarlosFinancialAdvisoryPublisher Create()=>new(
                new CarlosFinancialEvidenceService(
                    new CarlosRafaelEvidenceReader(messages),
                    new CarlosSamuelEvidenceReader(messages),
                    new CarlosMiguelEvidenceReader(messages)),
                messages,new RacIndividualMemoryReader(factory));
            var publisher=Create();
            var correlation=Guid.NewGuid();
            var r=Guid.NewGuid(); var s=Guid.NewGuid(); var m=Guid.NewGuid();
            var now=DateTimeOffset.UtcNow;
            Task<RAC.Application.RacAgentMessage> Run()=>publisher.PublishAsync(
                correlation,r,s,m,now,TimeSpan.FromMinutes(15),default);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(Run);
            Assert.Empty(await db.AgentMessages.ToListAsync());
            var member=await db.OrganizationMembers.SingleAsync(x=>x.Id=="carlos");
            member.State="ACTIVE"; member.Role="RESEARCH";
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(Run);
            Assert.Empty(await db.AgentMessages.ToListAsync());
            member.Role="RISK";
            await db.SaveChangesAsync();
            var ownMessageId=Guid.NewGuid();
            db.AgentMessages.AddRange(
                new RacAgentMessageRecord { Id=ownMessageId,CorrelationId=Guid.NewGuid(),
                    Sender="rafael",Recipient="carlos",Kind="RiskNotice",
                    Content="Synthetic private risk evidence",CreatedUtc=now },
                new RacAgentMessageRecord { Id=Guid.NewGuid(),CorrelationId=Guid.NewGuid(),
                    Sender="daniel",Recipient="rebeca",Kind="Report",
                    Content="Other agent private research",CreatedUtc=now },
                new RacAgentMessageRecord { Id=Guid.NewGuid(),CorrelationId=Guid.NewGuid(),
                    Sender="lucas",Recipient="ana",Kind="Report",
                    Content="Other agent private coordination",CreatedUtc=now });
            db.AgentTasks.AddRange(
                new RacAgentTaskRecord { Id=Guid.NewGuid(),Leader="carlos",
                    Specialist="rafael",Description="Private risk task",Status="Pending",UpdatedUtc=now },
                new RacAgentTaskRecord { Id=Guid.NewGuid(),Leader="rebeca",
                    Specialist="daniel",Description="Unrelated research task",Status="Pending",UpdatedUtc=now });
            await db.SaveChangesAsync();
            var ownSnapshot=await new RacIndividualExecutorMemoryAccess(
                new RacCollectiveExecutorBoundary(publisher),new RacIndividualMemoryReader(factory))
                .ReadAsync(publisher,100,default);
            Assert.Equal("carlos",ownSnapshot.MemberId);
            Assert.Contains(ownSnapshot.Messages,x=>x.Id==ownMessageId);
            Assert.DoesNotContain(ownSnapshot.Messages,x=>x.Recipient=="rebeca" || x.Recipient=="ana");
            Assert.Single(ownSnapshot.Tasks);
            Assert.All(ownSnapshot.Tasks,x=>Assert.Equal("carlos",x.Leader));
            var first=await Run();
            Assert.Equal("carlos",first.Sender);
            Assert.Equal("ana",first.Recipient);
            publisher=Create(); // Simulated process recomposition.
            var second=await Run();
            Assert.Equal(first.Id,second.Id);
            Assert.Equal(4,await db.AgentMessages.CountAsync());
            member.State="PAUSED";
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(Run);
            Assert.Equal(4,await db.AgentMessages.CountAsync());
            Assert.False(await db.Orders.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
