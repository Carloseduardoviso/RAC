using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveMemoryAuthorizationSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [Fact]
    public async Task CompletedRecordedReviewsNeverEstablishAuthenticatedAuthorization()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_COLLECTIVE_AUTH_INSPECT_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            long knowledgeId;
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                var now=DateTimeOffset.UtcNow;
                db.ResearchPublications.Add(new ResearchPublicationRecord{
                    Doi="10.1234/authorization-inspection",Title="Synthetic proof",AuthorsJson="[]",DiscoveredUtc=now});
                var knowledge=new ResearchKnowledgeRecord{
                    Doi="10.1234/authorization-inspection",Category="METHOD",Term="Synthetic",Evidence="Synthetic proof",ExtractedUtc=now};
                db.ResearchKnowledge.Add(knowledge);
                await db.SaveChangesAsync();
                knowledgeId=knowledge.Id;
            }
            var id=await new RacCollectiveMemoryStore(factory).RegisterAsync("rebeca",knowledgeId,null,default);
            var writer=new RacCollectiveMemoryReviewStore(factory);
            foreach(var reviewer in new[]{"ana","rebeca","carlos"})
                await writer.RecordAsync(new(id,reviewer,"synthetic-"+reviewer,true),default);
            var query=new RacCollectiveMemoryAuditQuery(new RacCollectiveMemoryAuditReader(factory));
            var inspection=await new RacCollectiveMemoryAuthorizationInspection(query).InspectAsync(id,default);
            Assert.NotNull(inspection);
            Assert.Equal("REVIEW_COMPLETE",inspection.RecordedState);
            Assert.Equal("AUTHENTICATED_EVIDENCE_REQUIRED",inspection.AuthorizationStatus);
            Assert.Equal(3,inspection.RecordedReviewers.Length);
            Assert.False(inspection.EligibleForResearchSharing);
            Assert.False(inspection.TradingAuthorized);
            Assert.Null(await new RacCollectiveMemoryAuthorizationInspection(query).InspectAsync(Guid.NewGuid(),default));
            await using var check=new RacDbContext(options);
            Assert.Equal(3,await check.CollectiveMemoryReviews.CountAsync());
            Assert.Equal(1,await check.CollectiveMemory.CountAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}
