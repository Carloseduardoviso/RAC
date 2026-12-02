using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveMemoryAuditSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [Fact]
    public async Task ReadsBothSourcesAndRecordedDecisionsWithoutMutation()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_COLLECTIVE_AUDIT_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            var now=DateTimeOffset.UtcNow;
            var executionId=new string('A',64);
            long knowledgeId;
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                db.ResearchPublications.Add(new ResearchPublicationRecord{Doi="10.1234/audit",Title="Synthetic audit",AuthorsJson="[]",DiscoveredUtc=now});
                var knowledge=new ResearchKnowledgeRecord{Doi="10.1234/audit",Category="METHOD",Term="Audit",Evidence="Synthetic evidence",ExtractedUtc=now};
                db.ResearchKnowledge.Add(knowledge);
                db.ResearchQuantitativeExecutions.Add(new ResearchQuantitativeExecutionRecord{ExecutionId=executionId,ConfigurationId=new string('B',64),SourceSha256=new string('C',64),Symbol="ABCUSDT",Month=new DateOnly(2026,5,1),EngineVersion="TEST",ParametersJson="{}",ResultJson="{}",RecordedUtc=now});
                await db.SaveChangesAsync();
                knowledgeId=knowledge.Id;
            }
            var store=new RacCollectiveMemoryStore(factory);
            var knowledgeMemory=await store.RegisterAsync("rebeca",knowledgeId,null,default);
            var executionMemory=await store.RegisterAsync("gabriel",null,executionId,default);
            IRacCollectiveMemoryAuditQuery reader=new RacCollectiveMemoryAuditQuery(new RacCollectiveMemoryAuditReader(factory));
            var pending=await reader.ReadAsync(knowledgeMemory,default);
            Assert.NotNull(pending);
            Assert.Equal("PENDING_REVIEW",pending.History.RecordedState);
            Assert.Empty(pending.History.Reviews);
            Assert.Equal("10.1234/audit",pending.Origin.PublicationDoi);
            var reviews=new RacCollectiveMemoryReviewStore(factory);
            await reviews.RecordAsync(new(knowledgeMemory,"carlos","synthetic-audit",false),default);
            var recovered=await new RacCollectiveMemoryAuditReader(new Factory(options)).ReadAsync(knowledgeMemory,default);
            Assert.NotNull(recovered);
            Assert.Equal(pending.Origin,recovered.Origin);
            Assert.Equal("REJECTED",recovered.History.RecordedState);
            Assert.False(Assert.Single(recovered.History.Reviews).Approved);
            Assert.Equal(recovered.Origin.MemoryId,recovered.History.MemoryId);
            Assert.Equal(recovered.Origin.RegisteredUtc,recovered.History.CreatedUtc);
            var quantitative=await reader.ReadAsync(executionMemory,default);
            Assert.NotNull(quantitative);
            Assert.Equal("QUANTITATIVE_EXECUTION",quantitative.Origin.SourceType);
            Assert.Equal(executionId,quantitative.Origin.SourceId);
            Assert.Equal(new string('C',64),quantitative.Origin.SourceSha256);
            Assert.Equal("PENDING_REVIEW",quantitative.History.RecordedState);
            Assert.Null(await reader.ReadAsync(Guid.Empty,default));
            Assert.Null(await reader.ReadAsync(Guid.NewGuid(),default));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>reader.ReadAsync(knowledgeMemory,new CancellationToken(true)));
            var concurrent=await Task.WhenAll(Enumerable.Range(0,8)
                .Select(_=>new RacCollectiveMemoryAuditReader(new Factory(options))
                    .ReadAsync(knowledgeMemory,default)));
            Assert.All(concurrent,snapshot=>
            {
                Assert.NotNull(snapshot);
                Assert.Equal(recovered.Origin,snapshot.Origin);
                Assert.Equal("REJECTED",snapshot.History.RecordedState);
                Assert.Equal(recovered.History.Reviews.ToArray(),snapshot.History.Reviews.ToArray());
            });
            await using var check=new RacDbContext(options);
            Assert.Equal(2,await check.CollectiveMemory.CountAsync());
            Assert.Equal(1,await check.CollectiveMemoryReviews.CountAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}
