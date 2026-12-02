using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveMemoryLeadershipIsolationSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [Fact]
    public async Task RecordedApprovalDoesNotAuthorizeUnverifiedLeadershipRequests()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_COLLECTIVE_LEADERSHIP_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            long knowledgeId;
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                var now=DateTimeOffset.UtcNow;
                db.ResearchPublications.Add(new ResearchPublicationRecord{Doi="10.1234/leadership-isolation",Title="Synthetic evidence",AuthorsJson="[]",DiscoveredUtc=now});
                var knowledge=new ResearchKnowledgeRecord{Doi="10.1234/leadership-isolation",Category="METHOD",Term="Isolation",Evidence="Synthetic evidence",ExtractedUtc=now};
                db.ResearchKnowledge.Add(knowledge);
                await db.SaveChangesAsync();
                knowledgeId=knowledge.Id;
            }
            var id=await new RacCollectiveMemoryStore(factory).RegisterAsync("rebeca",knowledgeId,null,default);
            var reviews=new RacCollectiveMemoryReviewStore(factory);
            foreach(var leader in new[]{"ana","rebeca","carlos"})
                await reviews.RecordAsync(new(id,leader,"synthetic-"+leader,true),default);
            var reader=new RacCollectiveMemoryAuditReader(factory);
            var before=await reader.ReadAsync(id,default);
            Assert.NotNull(before);
            Assert.Equal("REVIEW_COMPLETE",before.History.RecordedState);
            Assert.Equal(3,before.History.Reviews.Count);
            var service=new RacCollectiveMemoryLeadershipReview();
            var decisions=await Task.WhenAll(
                service.RecordAnaAsync(id,"synthetic-ana",true,default),
                service.RecordRebecaAsync(id,"synthetic-rebeca",true,default),
                service.RecordCarlosAsync(id,"synthetic-carlos",true,default));
            Assert.All(decisions,d=>{
                Assert.Equal("EVIDENCE_NOT_VERIFIED",d.State);
                Assert.False(d.EligibleForResearchSharing);
                Assert.False(d.TradingAuthorized);
            });
            var after=await reader.ReadAsync(id,default);
            Assert.NotNull(after);
            Assert.Equal(before.Origin,after.Origin);
            Assert.Equal(before.History.RecordedState,after.History.RecordedState);
            Assert.Equal(before.History.Reviews.ToArray(),after.History.Reviews.ToArray());
            await using var check=new RacDbContext(options);
            Assert.Equal(1,await check.CollectiveMemory.CountAsync());
            Assert.Equal(3,await check.CollectiveMemoryReviews.CountAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}
