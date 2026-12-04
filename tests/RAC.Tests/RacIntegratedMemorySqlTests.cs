using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;
using RAC.Domain;

namespace RAC.Tests;

public sealed class RacIntegratedMemorySqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task TwentyOneMembersRecoverOnlyTheirCommunicationMetadata()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_INTEGRATED_MEMORY_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        try
        {
            string[] ids;
            var expected = new Dictionary<string,HashSet<Guid>>();
            var now = DateTimeOffset.UtcNow;
            await using (var db = new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                ids = await db.OrganizationMembers.Select(x=>x.Id).OrderBy(x=>x).ToArrayAsync();
                Assert.Equal(21, ids.Length);
                foreach (var id in ids) expected[id] = new();
                for (var i=0;i<ids.Length;i++)
                {
                    var sender=ids[i];
                    var recipient=ids[(i+1)%ids.Length];
                    var key=Guid.NewGuid();
                    expected[sender].Add(key);
                    expected[recipient].Add(key);
                    db.AgentMessages.Add(new RacAgentMessageRecord { Id=key,CorrelationId=key,
                        Sender=sender,Recipient=recipient,Kind="Report",Content="Synthetic private payload",CreatedUtc=now });
                    db.AgentTasks.Add(new RacAgentTaskRecord { Id=key,Leader=sender,Specialist=recipient,
                        Description="Synthetic task",Status="Pending",UpdatedUtc=now });
                }
                await db.SaveChangesAsync();
            }
            for(var pass=0;pass<2;pass++)
            {
                var reader=new RacIndividualMemoryReader(new Factory(options));
                foreach(var id in ids)
                {
                    var snapshot=await reader.ReadSnapshotAsync(id,100,default);
                    Assert.Equal(id,snapshot.MemberId);
                    Assert.Equal(expected[id].OrderBy(x=>x),snapshot.Messages.Select(x=>x.Id).OrderBy(x=>x));
                    Assert.Equal(expected[id].OrderBy(x=>x),snapshot.Tasks.Select(x=>x.Id).OrderBy(x=>x));
                    Assert.DoesNotContain("Synthetic private payload",System.Text.Json.JsonSerializer.Serialize(snapshot));
                }
            }
            await using var verify=new RacDbContext(options);
            Assert.Equal(21,await verify.AgentMessages.CountAsync());
            Assert.Equal(21,await verify.AgentTasks.CountAsync());
            Assert.False(await verify.Orders.AnyAsync());
            Assert.False(await verify.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var cleanup=new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
