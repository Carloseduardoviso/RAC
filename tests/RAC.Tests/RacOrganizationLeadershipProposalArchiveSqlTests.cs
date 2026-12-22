using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Domain;
using RAC.Infrastructure;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacOrganizationLeadershipProposalArchiveSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task ArchiveIsIdempotentAndPreservesHistoricalProposalsWithoutProvisioning()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_LEADERSHIP_PROPOSAL_ARCHIVE_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=factory.CreateDbContext();
            var migrations=db.Database.GetMigrations().ToArray();
            var target=Assert.Single(migrations,x=>x.EndsWith("_OrganizationLeadershipProposalEvidence",StringComparison.Ordinal));
            await db.GetService<IMigrator>().MigrateAsync(target);
            var departments=new RacOrganizationDepartmentStore(factory);
            Assert.True(await departments.CreateAsync("quant-planning","Quant planning",new[]{"LEAD_QUANTITATIVE"},default));
            var demandArchive=new RacOrganizationLeadershipDemandArchive(factory);
            var demand=await demandArchive.RecordAsync(1,10,default);
            var request=new RacOrganizationLeadershipProposalReader.Request("virtual-quant-lead","Quant leader","LEAD_QUANTITATIVE",
                "quant-planning","rebeca",1,10,demand.EvidenceSha256);
            var reader=new RacOrganizationLeadershipProposalReader(factory);
            var proposed=await reader.ProposeAsync(request,default);
            Assert.False(await db.OrganizationLeadershipProposalEvidence.AnyAsync());
            var archive=new RacOrganizationLeadershipProposalArchive(factory);
            var receipts=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>archive.RecordAsync(request,default)));
            Assert.Single(receipts,x=>x.Created);
            Assert.All(receipts,x=>{
                Assert.Equal(proposed.ProposalSha256,x.Proposal.ProposalSha256);
                Assert.Equal("PENDING_HOMOLOGATION",x.Proposal.State);
                Assert.False(x.Proposal.RegistrationAuthorized);
                Assert.False(x.Proposal.ExecutionAuthorized);
                Assert.False(x.Proposal.TradingAuthorized);
            });
            var stored=Assert.Single(await db.OrganizationLeadershipProposalEvidence.AsNoTracking().ToListAsync());
            Assert.Equal(proposed.ProposalSha256,stored.ProposalSha256);
            Assert.Equal(proposed.ProposalSha256,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stored.EvidenceJson))));
            Assert.Equal(demand.EvidenceSha256,stored.DemandEvidenceSha256);
            Assert.Equal(request.Id,stored.ProposedMemberId);
            Assert.Equal("PENDING_HOMOLOGATION",stored.State);
            using(var json=JsonDocument.Parse(stored.EvidenceJson))
            {
                Assert.Equal("RAC_LEADERSHIP_PROPOSAL_V1",json.RootElement.GetProperty("Schema").GetString());
                Assert.Equal(demand.EvidenceSha256,json.RootElement.GetProperty("Request").GetProperty("DemandEvidenceSha256").GetString());
                Assert.Equal(stored.State,json.RootElement.GetProperty("State").GetString());
            }
            Assert.False((await archive.RecordAsync(request,default)).Created);
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",
                Description="MARKET_DISCOVERY",Status="Pending",UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(()=>archive.RecordAsync(request,default));
            var fresh=await demandArchive.RecordAsync(1,10,default);
            var changed=await archive.RecordAsync(request with {DemandEvidenceSha256=fresh.EvidenceSha256},default);
            Assert.True(changed.Created);
            Assert.NotEqual(stored.ProposalSha256,changed.Proposal.ProposalSha256);
            Assert.Equal(2,await db.OrganizationLeadershipProposalEvidence.CountAsync());

            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE rac.OrganizationLeadershipProposalEvidence SET EvidenceJson=N'{{}}' WHERE ProposalSha256={stored.ProposalSha256}"));
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM rac.OrganizationLeadershipProposalEvidence WHERE ProposalSha256={stored.ProposalSha256}"));
            var tracked=await db.OrganizationLeadershipProposalEvidence.SingleAsync(x=>x.ProposalSha256==stored.ProposalSha256);
            tracked.EvidenceJson="{}";
            await Assert.ThrowsAsync<InvalidOperationException>(()=>db.SaveChangesAsync());
            db.ChangeTracker.Clear();
            tracked=await db.OrganizationLeadershipProposalEvidence.SingleAsync(x=>x.ProposalSha256==stored.ProposalSha256);
            db.OrganizationLeadershipProposalEvidence.Remove(tracked);
            Assert.Throws<InvalidOperationException>(()=>db.SaveChanges());
            db.ChangeTracker.Clear();

            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO rac.OrganizationLeadershipProposalEvidence (ProposalSha256,DemandEvidenceSha256,ProposedMemberId,State,EvidenceJson,RecordedUtc) VALUES ({new string('F',64)},{new string('0',64)},'virtual-invalid','PENDING_HOMOLOGATION',N'{{}}',SYSUTCDATETIME())"));
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO rac.OrganizationLeadershipProposalEvidence (ProposalSha256,DemandEvidenceSha256,ProposedMemberId,State,EvidenceJson,RecordedUtc) VALUES ({new string('E',64)},{fresh.EvidenceSha256},'virtual-invalid','ACTIVE',N'{{}}',SYSUTCDATETIME())"));
            var previous=migrations[Array.IndexOf(migrations,target)-1];
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.GetService<IMigrator>().MigrateAsync(previous));
            Assert.Equal(2,await db.OrganizationLeadershipProposalEvidence.CountAsync());
            Assert.Equal(21,await db.OrganizationMembers.CountAsync());
            Assert.False(await db.OrganizationMembers.AnyAsync(x=>x.Id==request.Id));
            Assert.False(await db.AgentCredentials.AnyAsync(x=>x.AgentId==request.Id));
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
