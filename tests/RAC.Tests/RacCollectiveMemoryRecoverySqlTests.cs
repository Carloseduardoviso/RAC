using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveMemoryRecoverySqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task RecoversPersistedMemoryWithFreshContextsAndServices()
    {
        if(!OperatingSystem.IsWindows()) return;
        var database="RAC_COLLECTIVE_RECOVERY_TEST_"+Guid.NewGuid().ToString("N");
        var connection=@"Server=(localdb)\MSSQLLocalDB;Database="+database+
            ";Integrated Security=True;TrustServerCertificate=True";
        DbContextOptions<RacDbContext> Options()=>new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(connection).Options;
        try
        {
            Guid memoryId;
            long knowledgeId;
            RacCollectiveMemoryProvenanceReader.Origin? beforeOrigin;
            RacCollectiveMemoryHistoryReader.History? beforeHistory;
            {
                var options=Options();
                await using(var db=new RacDbContext(options))
                {
                    await db.Database.MigrateAsync();
                    var now=DateTimeOffset.UtcNow;
                    db.ResearchPublications.Add(new ResearchPublicationRecord{
                        Doi="10.1234/recovery",Title="Synthetic recovery evidence",AuthorsJson="[]",DiscoveredUtc=now});
                    var knowledge=new ResearchKnowledgeRecord{
                        Doi="10.1234/recovery",Category="METHOD",Term="Recovery",Evidence="Synthetic evidence",ExtractedUtc=now};
                    db.ResearchKnowledge.Add(knowledge);
                    await db.SaveChangesAsync();
                    knowledgeId=knowledge.Id;
                }
                var factory=new Factory(options);
                memoryId=await new RacCollectiveMemoryStore(factory).RegisterAsync("rebeca",knowledgeId,null,default);
                await new RacCollectiveMemoryReviewStore(factory).RecordAsync(
                    new(memoryId,"carlos","synthetic-recovery-risk",false),default);
                beforeOrigin=await new RacCollectiveMemoryProvenanceReader(factory).ReadAsync(memoryId,default);
                beforeHistory=await new RacCollectiveMemoryHistoryReader(factory).ReadAsync(memoryId,default);
                Assert.NotNull(beforeOrigin);
                Assert.NotNull(beforeHistory);
                Assert.Equal("REJECTED",beforeHistory.RecordedState);
            }
            // Fresh options, factory and services: no original reader or tracked context reused.
            Microsoft.Data.SqlClient.SqlConnection.ClearAllPools();
            var recoveredFactory=new Factory(Options());
            var afterOrigin=await new RacCollectiveMemoryProvenanceReader(recoveredFactory).ReadAsync(memoryId,default);
            var afterHistory=await new RacCollectiveMemoryHistoryReader(recoveredFactory).ReadAsync(memoryId,default);
            Assert.Equal(beforeOrigin,afterOrigin);
            Assert.NotNull(afterHistory);
            Assert.Equal(beforeHistory.MemoryId,afterHistory.MemoryId);
            Assert.Equal(beforeHistory.RegisteredBy,afterHistory.RegisteredBy);
            Assert.Equal(beforeHistory.CreatedUtc,afterHistory.CreatedUtc);
            Assert.Equal(beforeHistory.RecordedState,afterHistory.RecordedState);
            Assert.Equal(beforeHistory.Reviews.ToArray(),afterHistory.Reviews.ToArray());
            Assert.Equal(memoryId,await new RacCollectiveMemoryStore(recoveredFactory)
                .RegisterAsync("ana",knowledgeId,null,default));
            await using var check=new RacDbContext(Options());
            Assert.Equal(1,await check.CollectiveMemory.CountAsync());
            Assert.Equal(1,await check.CollectiveMemoryReviews.CountAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db=new RacDbContext(Options());
            await db.Database.EnsureDeletedAsync();
        }
    }
}
