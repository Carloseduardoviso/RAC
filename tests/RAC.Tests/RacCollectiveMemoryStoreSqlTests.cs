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
            var provenance=new RacCollectiveMemoryProvenanceReader(factory);
            var origin=await provenance.ReadAsync(ids[0],default);
            Assert.NotNull(origin);
            Assert.Equal("rebeca",origin.RegisteredBy);
            Assert.Equal("KNOWLEDGE",origin.SourceType);
            Assert.Equal(knowledgeId.ToString(System.Globalization.CultureInfo.InvariantCulture),origin.SourceId);
            Assert.Equal("10.1234/synthetic",origin.PublicationDoi);
            Assert.Equal(now,origin.SourceUtc);
            Assert.Null(origin.SourceSha256);
            var recovered=await new RacCollectiveMemoryProvenanceReader(factory).ReadAsync(execution,default);
            Assert.NotNull(recovered);
            Assert.Equal("gabriel",recovered.RegisteredBy);
            Assert.Equal("QUANTITATIVE_EXECUTION",recovered.SourceType);
            Assert.Equal(executionId,recovered.SourceId);
            Assert.Equal(new string('C',64),recovered.SourceSha256);
            Assert.Equal("TEST",recovered.EngineVersion);
            Assert.Equal(now,recovered.SourceUtc);
            Assert.Null(recovered.PublicationDoi);
            Assert.Null(await provenance.ReadAsync(Guid.Empty,default));
            Assert.Null(await provenance.ReadAsync(Guid.NewGuid(),default));
            var verifier=new RacCollectiveMemorySourceVerifier(factory);
            Assert.True(await verifier.ExistsAsync(ids[0],default));
            Assert.True(await verifier.ExistsAsync(execution,default));
            Assert.False(await verifier.ExistsAsync(Guid.NewGuid(),default));
            Assert.False(await verifier.ExistsAsync(Guid.Empty,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.RegisterAsync("unknown",knowledgeId,null,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.RegisterAsync("ana",long.MaxValue,null,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.RegisterAsync("ana",null,"missing",default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.RegisterAsync("ana",null,null,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>store.RegisterAsync("ana",knowledgeId,executionId,default));
            var reader=new RacCollectiveMemoryReader(factory);
            foreach(var leader in new[]{"ana","rebeca","carlos"})
            {
                var entries=await reader.ReadForReviewAsync(leader,500,default);
                Assert.Equal(2,entries.Count);
                Assert.Contains(entries,x=>x.Id==ids[0] && x.RegisteredBy=="rebeca");
                Assert.Contains(entries,x=>x.Id==execution && x.ExecutionId==executionId);
            }
            Assert.Single(await reader.ReadForReviewAsync("ana",1,default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadForReviewAsync("gabriel",500,default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadForReviewAsync("unknown",500,default));
            await Assert.ThrowsAsync<ArgumentException>(()=>reader.ReadForReviewAsync("ana",501,default));
            var history=new RacCollectiveMemoryHistoryReader(factory);
            var pending=await history.ReadAsync(ids[0],default);
            Assert.NotNull(pending);
            Assert.Empty(pending.Reviews);
            Assert.Equal("PENDING_REVIEW",pending.RecordedState);
            Assert.Null(await history.ReadAsync(Guid.Empty,default));
            Assert.Null(await history.ReadAsync(Guid.NewGuid(),default));
            var reviews=new RacCollectiveMemoryReviewStore(factory);
            var ana=new RAC.Application.RacCollectiveMemoryReview.Review(ids[0],"ana","synthetic-a",true);
            var repeated=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>reviews.RecordAsync(ana,default)));
            Assert.All(repeated,x=>Assert.Equal("PENDING_REVIEW",x.State));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reviews.RecordAsync(ana with {Approved=false},default));
            await Assert.ThrowsAsync<ArgumentException>(()=>reviews.RecordAsync(ana with {MemoryId=Guid.NewGuid()},default));
            await Assert.ThrowsAsync<ArgumentException>(()=>reviews.RecordAsync(ana with {ReviewerId="gabriel"},default));
            var technical=ana with {ReviewerId="rebeca",EvidenceId="synthetic-b"};
            Assert.Equal("PENDING_REVIEW",(await reviews.RecordAsync(technical,default)).State);
            var risk=ana with {ReviewerId="carlos",EvidenceId="synthetic-c"};
            var complete=await new RacCollectiveMemoryReviewStore(factory).RecordAsync(risk,default);
            Assert.Equal("REVIEW_COMPLETE",complete.State);
            Assert.True(complete.EligibleForResearchSharing);
            Assert.False(complete.TradingAuthorized);
            var rejected=await reviews.RecordAsync(risk with {MemoryId=execution,Approved=false},default);
            Assert.Equal("REJECTED",rejected.State);
            Assert.False(rejected.EligibleForResearchSharing);
            var recoveredHistory=await new RacCollectiveMemoryHistoryReader(factory).ReadAsync(ids[0],default);
            Assert.NotNull(recoveredHistory);
            Assert.Equal("rebeca",recoveredHistory.RegisteredBy);
            Assert.Equal("REVIEW_COMPLETE",recoveredHistory.RecordedState);
            Assert.Equal(3,recoveredHistory.Reviews.Count);
            Assert.All(recoveredHistory.Reviews,x=>Assert.True(x.Approved));
            Assert.Contains(recoveredHistory.Reviews,x=>x.ReviewerId=="ana" && x.EvidenceId=="synthetic-a");
            Assert.Contains(recoveredHistory.Reviews,x=>x.ReviewerId=="rebeca" && x.EvidenceId=="synthetic-b");
            Assert.Contains(recoveredHistory.Reviews,x=>x.ReviewerId=="carlos" && x.EvidenceId=="synthetic-c");
            Assert.Equal(recoveredHistory.Reviews.OrderBy(x=>x.RecordedUtc).ThenBy(x=>x.ReviewerId),recoveredHistory.Reviews);
            var rejectedHistory=await history.ReadAsync(execution,default);
            Assert.NotNull(rejectedHistory);
            Assert.Equal("REJECTED",rejectedHistory.RecordedState);
            Assert.False(Assert.Single(rejectedHistory.Reviews).Approved);
            await using var check=new RacDbContext(options);
            Assert.Equal(4,await check.CollectiveMemoryReviews.CountAsync());
            var updateError=await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>
                check.Database.ExecuteSqlRawAsync("UPDATE rac.CollectiveMemoryReviews SET Approved=0 WHERE ReviewerId='ana'"));
            Assert.Equal(51002,updateError.Number);
            var deleteError=await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>
                check.Database.ExecuteSqlRawAsync("DELETE FROM rac.CollectiveMemoryReviews WHERE ReviewerId='ana'"));
            Assert.Equal(51002,deleteError.Number);
            Assert.Equal(4,await check.CollectiveMemoryReviews.CountAsync());
            Assert.True(await check.CollectiveMemoryReviews.Where(x=>x.ReviewerId=="ana").Select(x=>x.Approved).SingleAsync());
            Assert.Equal(2,await check.CollectiveMemory.CountAsync());
            Assert.Equal("rebeca",(await check.CollectiveMemory.SingleAsync(x=>x.Id==ids[0])).RegisteredBy);
            Assert.Equal("Synthetic evidence",(await check.ResearchKnowledge.SingleAsync(x=>x.Id==knowledgeId)).Evidence);
            Assert.Equal("{}",(await check.ResearchQuantitativeExecutions.SingleAsync(x=>x.ExecutionId==executionId)).ResultJson);
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally {await using var db=new RacDbContext(options);await db.Database.EnsureDeletedAsync();}
    }
}
