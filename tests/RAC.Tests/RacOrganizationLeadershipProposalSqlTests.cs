using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationLeadershipProposalSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    [Fact]
    public async Task FactoryBindsConfiguredCompetencyAndFreshArchivedDemandWithoutProvisioning()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_LEADERSHIP_PROPOSAL_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=factory.CreateDbContext();
            await db.Database.MigrateAsync();
            var departments=new RacOrganizationDepartmentStore(factory);
            Assert.True(await departments.CreateAsync("quant-planning","Quant planning",new[]{"LEAD_QUANTITATIVE","RISK"},default));
            var demand=new RacOrganizationLeadershipDemandArchive(factory);
            var archived=await demand.RecordAsync(1,10,default);
            var reader=new RacOrganizationLeadershipProposalReader(factory);
            var request=new RacOrganizationLeadershipProposalReader.Request("virtual-quant-lead","Quant leader",
                "LEAD_QUANTITATIVE","quant-planning","rebeca",1,10,archived.EvidenceSha256);
            var proposal=await reader.ProposeAsync(request,default);
            Assert.Equal("PENDING_HOMOLOGATION",proposal.State);
            Assert.Equal("rebeca",proposal.ReportsTo);
            Assert.Equal("LEAD_QUANTITATIVE",proposal.Role);
            Assert.Equal(archived.EvidenceSha256,proposal.DemandEvidenceSha256);
            Assert.False(proposal.RegistrationAuthorized);
            Assert.False(proposal.TradingAuthorized);
            Assert.False(proposal.ExecutionAuthorized);
            Assert.Equal(proposal.ProposalSha256,(await reader.ProposeAsync(request,default)).ProposalSha256);
            await Assert.ThrowsAsync<ArgumentException>(()=>reader.ProposeAsync(request with{Role="RISK"},default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ProposeAsync(request with{Role="LEAD_MISSING"},default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ProposeAsync(request with{ReportsTo="daniel"},default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ProposeAsync(request with{DemandEvidenceSha256=new string('0',64)},default));
            await Assert.ThrowsAsync<ArgumentException>(()=>reader.ProposeAsync(request with{Id="ana"},default));
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",
                Description="MARKET_DISCOVERY",Status="Pending",UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ProposeAsync(request,default));
            var newDemand=await demand.RecordAsync(1,10,default);
            Assert.NotEqual(proposal.ProposalSha256,(await reader.ProposeAsync(request with{DemandEvidenceSha256=newDemand.EvidenceSha256},default)).ProposalSha256);
            Assert.Equal(21,await db.OrganizationMembers.CountAsync());
            Assert.False(await db.OrganizationComputeReservations.AnyAsync());
            Assert.False(await db.Orders.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var cleanup=factory.CreateDbContext();
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
