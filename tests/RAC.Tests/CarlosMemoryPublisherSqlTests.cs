using Microsoft.EntityFrameworkCore;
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
            var first=await Run();
            Assert.Equal("carlos",first.Sender);
            Assert.Equal("ana",first.Recipient);
            publisher=Create(); // Simulated process recomposition.
            var second=await Run();
            Assert.Equal(first.Id,second.Id);
            Assert.Single(await db.AgentMessages.ToListAsync());
            member.State="PAUSED";
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(Run);
            Assert.Single(await db.AgentMessages.ToListAsync());
            Assert.False(await db.Orders.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
