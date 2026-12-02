using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveMemoryStoreSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [Fact]
    public async Task RegistersExistingSourcesOnceAndPreservesProvenance()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_COLLECTIVE_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            long knowledgeId;
            var now=DateTimeOffset.UtcNow;
            var executionId=new string('A',64);
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                db.ResearchPublications.Add(new ResearchPublicationRecord{Doi="10.1234/synthetic",Title="Synthetic research",AuthorsJson="[]",DiscoveredUtc=now});
                var knowledge=new ResearchKnowledgeRecord{Doi="10.1234/synthetic",Category="METHOD",Term="Synthetic",Evidence="Synthetic evidence",ExtractedUtc=now};
                db.ResearchKnowledge.Add(knowledge);
                db.ResearchQuantitativeExecutions.Add(new ResearchQuantitativeExecutionRecord{ExecutionId=executionId,ConfigurationId=new string('B',64),SourceSha256=new string('C',64),Symbol="ABCUSDT",Month=new DateOnly(2026,5,1),EngineVersion="TEST",ParametersJson="{}",ResultJson="{}",RecordedUtc=now});
                await db.SaveChangesAsync();
                knowledgeId=knowledge.Id;
            }
            var store=new RacCollectiveMemoryStore(factory);
            var ids=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>store.RegisterAsync("rebeca",knowledgeId,null,default)));
            Assert.Single(ids.Distinct());
            Assert.Equal(ids[0],await new RacCollectiveMemoryStore(factory).RegisterAsync("ana",knowledgeId,null,default));
            var execution=await store.RegisterAsync("gabriel",null,executionId,default);
            Assert.NotEqual(ids[0],execution);
            await Assert.ThrowsAsync<ArgumentException>(()=>store.RegisterAsync("unknown",knowledgeId,null,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.RegisterAsync("ana",long.MaxValue,null,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.RegisterAsync("ana",null,"missing",default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.RegisterAsync("ana",null,null,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.RegisterAsync("ana",knowledgeId,executionId,default));
            await using var check=new RacDbContext(options);
            Assert.Equal(2,await check.CollectiveMemory.CountAsync());
            Assert.Equal("rebeca",(await check.CollectiveMemory.SingleAsync(x=>x.Id==ids[0])).RegisteredBy);
            Assert.Equal("Synthetic evidence",(await check.ResearchKnowledge.SingleAsync(x=>x.Id==knowledgeId)).Evidence);
            Assert.Equal("{}",(await check.ResearchQuantitativeExecutions.SingleAsync(x=>x.ExecutionId==executionId)).ResultJson);
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally {await using var db=new RacDbContext(options);await db.Database.EnsureDeletedAsync();}
    }
}
