using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;
public sealed class RacOrganizationTrainingReaderSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    [Fact]
    public async Task PlansComeFromPersistedRolesAndPendingRegistrationNeverGrantsActivation()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_TRAINING_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=factory.CreateDbContext();
            await db.Database.MigrateAsync();
            var reader=new RacOrganizationTrainingReader(factory,TimeProvider.System);
            var plans=await reader.ReadPlansAsync(default);
            Assert.Equal(21,plans.Count);
            Assert.All(plans,x=>Assert.False(x.Plan.ActivationAuthorized));
            Assert.True(await new RacOrganizationProvisioningStore(factory).RegisterAsync("virtual-training","Training","MARKET_DISCOVERY",default));
            plans=await reader.ReadPlansAsync(default);
            var pending=Assert.Single(plans,x=>x.Plan.MemberId=="virtual-training");
            Assert.Equal("PENDING_HOMOLOGATION",pending.MemberState);
            Assert.Equal("MARKET_DISCOVERY",pending.Plan.Role);
            var result=await reader.AssessAsync("virtual-training",[],default);
            Assert.Equal("TRAINING_INCOMPLETE",result.Assessment.Status);
            Assert.False(result.Assessment.ActivationAuthorized);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.AssessAsync("VIRTUAL-TRAINING",[],default));
            Assert.False(await db.TestnetOrders.AnyAsync());
            Assert.False(await db.Orders.AnyAsync());
            Assert.Equal(22,await db.OrganizationMembers.CountAsync());
        }
        finally{await using var cleanup=factory.CreateDbContext();await cleanup.Database.EnsureDeletedAsync();}
    }
}
