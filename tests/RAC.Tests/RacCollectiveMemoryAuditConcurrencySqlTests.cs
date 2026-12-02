using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveMemoryAuditConcurrencySqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    [Fact]
    public async Task ConcurrentAuditReadersPreserveConsistentRecordedStates()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_COLLECTIVE_AUDIT_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct=timeout.Token;
        try
        {
            long knowledgeId;
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync(ct);
                var now=DateTimeOffset.UtcNow;
                db.ResearchPublications.Add(new ResearchPublicationRecord{Doi="10.1234/concurrent-audit",Title="Synthetic audit",AuthorsJson="[]",DiscoveredUtc=now});
                var knowledge=new ResearchKnowledgeRecord{Doi="10.1234/concurrent-audit",Category="METHOD",Term="Concurrency",Evidence="Synthetic evidence",ExtractedUtc=now};
                db.ResearchKnowledge.Add(knowledge);
                await db.SaveChangesAsync(ct);
                knowledgeId=knowledge.Id;
            }
            var id=await new RacCollectiveMemoryStore(factory).RegisterAsync("rebeca",knowledgeId,null,ct);
            var before=await new RacCollectiveMemoryAuditReader(factory).ReadAsync(id,ct);
            Assert.NotNull(before);
            Assert.Equal("PENDING_REVIEW",before.History.RecordedState);
            var readers=Enumerable.Range(0,8).Select(async _=>
            {
                for(var i=0;i<3;i++)
                {
                    var snapshot=await new RacCollectiveMemoryAuditReader(factory).ReadAsync(id,ct);
                    Assert.NotNull(snapshot);
                    Assert.Equal(before.Origin,snapshot.Origin);
                    Assert.Equal(id,snapshot.History.MemoryId);
                    Assert.Equal(snapshot.Origin.RegisteredUtc,snapshot.History.CreatedUtc);
                    if(snapshot.History.RecordedState=="PENDING_REVIEW")
                        Assert.Empty(snapshot.History.Reviews);
                    else
                    {
                        Assert.Equal("REJECTED",snapshot.History.RecordedState);
                        var review=Assert.Single(snapshot.History.Reviews);
                        Assert.Equal("carlos",review.ReviewerId);
                        Assert.False(review.Approved);
                    }
                }
            }).ToArray();
            var writer=new RacCollectiveMemoryReviewStore(factory).RecordAsync(new(id,"carlos","synthetic-concurrent-audit",false),ct);
            await Task.WhenAll(readers.Append(writer));
            var after=await new RacCollectiveMemoryAuditReader(factory).ReadAsync(id,ct);
            Assert.NotNull(after);
            Assert.Equal("REJECTED",after.History.RecordedState);
            Assert.Equal(before.Origin,after.Origin);
            Assert.False(Assert.Single(after.History.Reviews).Approved);
            await using var check=new RacDbContext(options);
            Assert.Equal(1,await check.CollectiveMemory.CountAsync(ct));
            Assert.Equal(1,await check.CollectiveMemoryReviews.CountAsync(ct));
            Assert.False(await check.TestnetOrders.AnyAsync(ct));
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}
