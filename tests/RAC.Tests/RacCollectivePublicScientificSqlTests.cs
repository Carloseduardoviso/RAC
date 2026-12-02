using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectivePublicScientificSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [RacCrossrefLiveFact]
    public async Task ExplicitPublicInspectionPreservesUnapprovedMemory()
    {
        Assert.Equal("1",Environment.GetEnvironmentVariable("RAC_CROSSREF_LIVE_CHECK"));
        Assert.True(OperatingSystem.IsWindows());
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_COLLECTIVE_LIVE_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=new RacDbContext(options);
            await db.Database.MigrateAsync();
            var now=DateTimeOffset.UtcNow;
            const string doi="10.1038/nature14539";
            db.ResearchPublications.Add(new ResearchPublicationRecord{Doi=doi,Title="Deep learning",AuthorsJson="[]",DiscoveredUtc=now});
            var knowledge=new ResearchKnowledgeRecord{Doi=doi,Category="METHOD",Term="Deep learning",Evidence="Deep learning",ExtractedUtc=now};
            db.ResearchKnowledge.Add(knowledge);
            await db.SaveChangesAsync();
            var id=await new RacCollectiveMemoryStore(factory).RegisterAsync("rebeca",knowledge.Id,null,default);
            var result=await RacCollectiveScientificInspection.InspectPublicAsync(factory,id,default);
            Assert.Equal(id,result.MemoryId);
            Assert.Equal(knowledge.Id,result.KnowledgeId);
            Assert.Equal("TITLE_MENTION_REPRODUCED",result.BibliographicStatus);
            Assert.Equal("NOT_ESTABLISHED",result.Classification.ScientificStatus);
            Assert.Equal("NOT_ESTABLISHED",result.Classification.ReviewStatus);
            Assert.False(result.Classification.SharingAuthorized);
            Assert.False(result.Classification.TradingAuthorized);
            Assert.Equal("SOURCE_MISSING",(await RacCollectiveScientificInspection.InspectPublicAsync(factory,Guid.Empty,default)).BibliographicStatus);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>RacCollectiveScientificInspection.InspectPublicAsync(factory,id,new CancellationToken(true)));
            Assert.Equal(1,await db.CollectiveMemory.CountAsync());
            Assert.False(await db.CollectiveMemoryReviews.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}
