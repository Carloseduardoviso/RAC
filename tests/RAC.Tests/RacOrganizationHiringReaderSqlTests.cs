using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationHiringReaderSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [Fact]
    public async Task ConcurrentEvaluationsAreReadOnlyAndReevaluateAfterProposal()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_HIRING_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=new RacDbContext(options);
            await db.Database.MigrateAsync();
            var initial=await db.OrganizationMembers.CountAsync();
            foreach(var state in new[]{"Pending","Running"})
                db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",Description="MARKET_DISCOVERY",Status=state,UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            var reader=new RacOrganizationHiringReader(factory);
            var evaluation=Guid.NewGuid();
            var results=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>reader.EvaluateAsync(evaluation,1,2,default)));
            var expected=Assert.Single(results[0]);
            Assert.All(results,r=>Assert.Equal(expected,Assert.Single(r)));
            Assert.False(expected.Proposal.TradingAuthorized);
            Assert.Equal(initial,await db.OrganizationMembers.CountAsync());
            Assert.Equal(2,await db.AgentTasks.CountAsync());
            var store=new RacOrganizationProvisioningStore(factory);
            Assert.True(await store.RegisterAsync(expected.Proposal.Id,expected.Proposal.Name,expected.Proposal.Role,default));
            Assert.Empty(await reader.EvaluateAsync(Guid.NewGuid(),1,2,default));
            Assert.Equal(initial+1,await db.OrganizationMembers.CountAsync());
            Assert.Empty(await db.TestnetOrders.ToListAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}