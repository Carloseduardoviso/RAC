using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Domain;
using RAC.Infrastructure;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacOrganizationLeadershipDemandArchiveSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    [Fact]
    public async Task ArchiveIsContentAddressedIdempotentAndAppendOnly()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_LEADERSHIP_ARCHIVE_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=factory.CreateDbContext();
            await db.GetService<IMigrator>().MigrateAsync("20261222181839_OrganizationLeadershipDemandEvidence");
            var archive=new RacOrganizationLeadershipDemandArchive(factory);
            var first=await archive.RecordAsync(5,10,default);
            Assert.True(first.Created);
            Assert.False(first.RegistrationAuthorized);
            Assert.False(first.TradingAuthorized);
            var repeated=await new RacOrganizationLeadershipDemandArchive(factory).RecordAsync(5,10,default);
            Assert.False(repeated.Created);
            Assert.Equal(first.EvidenceSha256,repeated.EvidenceSha256);
            var concurrent=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>archive.RecordAsync(5,10,default)));
            Assert.All(concurrent,x=>{Assert.False(x.Created);Assert.Equal(first.EvidenceSha256,x.EvidenceSha256);});
            var stored=Assert.Single(await db.OrganizationLeadershipDemandEvidence.AsNoTracking().ToListAsync());
            Assert.Equal(first.EvidenceSha256,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stored.EvidenceJson))));
            using var doc=JsonDocument.Parse(stored.EvidenceJson);
            Assert.Equal("RAC_LEADERSHIP_DEMAND_V1",doc.RootElement.GetProperty("Schema").GetString());
            Assert.Equal(21,doc.RootElement.GetProperty("Members").GetArrayLength());
            Assert.Equal(3,doc.RootElement.GetProperty("Loads").GetArrayLength());
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="rebeca",Specialist="daniel",Description="TEST",
                Status="Pending",UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            var changed=await archive.RecordAsync(5,10,default);
            Assert.True(changed.Created);
            Assert.NotEqual(first.EvidenceSha256,changed.EvidenceSha256);
            Assert.Equal(2,await db.OrganizationLeadershipDemandEvidence.CountAsync());
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE rac.OrganizationLeadershipDemandEvidence SET EvidenceJson=N'{{}}' WHERE EvidenceSha256={first.EvidenceSha256}"));
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM rac.OrganizationLeadershipDemandEvidence WHERE EvidenceSha256={first.EvidenceSha256}"));
            var tracked=await db.OrganizationLeadershipDemandEvidence.SingleAsync(x=>x.EvidenceSha256==first.EvidenceSha256);
            tracked.EvidenceJson="{}";
            await Assert.ThrowsAsync<InvalidOperationException>(()=>db.SaveChangesAsync());
            db.ChangeTracker.Clear();
            var applied=(await db.Database.GetAppliedMigrationsAsync()).ToArray();
            Assert.EndsWith("_OrganizationLeadershipDemandEvidence",applied[^1]);
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.GetService<IMigrator>().MigrateAsync(applied[^2]));
            Assert.Equal(2,await db.OrganizationLeadershipDemandEvidence.CountAsync());
            Assert.Empty(await db.TestnetOrders.AsNoTracking().ToListAsync());
            Assert.Empty(await db.Orders.AsNoTracking().ToListAsync());
        }
        finally
        {
            await using var cleanup=factory.CreateDbContext();
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
