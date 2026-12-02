using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;
using System.Net;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacCollectiveScientificInspectionSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }

    private sealed class Handler(string scenario):HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            Assert.Equal(HttpMethod.Get,request.Method);
            Assert.Equal("api.crossref.org",request.RequestUri!.Host);
            Assert.Null(request.Headers.Authorization);
            var doi=scenario=="doi"?"10.1234/other":"10.1234/inspection";
            var title=scenario=="title"?"Study of markets":"Study of drawdown";
            return Task.FromResult(new HttpResponseMessage(scenario=="http"?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK)
            {
                RequestMessage=request,
                Content=new StringContent(JsonSerializer.Serialize(new{message=new{DOI=doi,title=new[]{title}}}))
            });
        }
    }

    [Theory]
    [InlineData("valid","TITLE_MENTION_REPRODUCED",1)]
    [InlineData("title","TITLE_MENTION_NOT_REPRODUCED",1)]
    [InlineData("doi","METADATA_UNAVAILABLE",1)]
    [InlineData("http","METADATA_UNAVAILABLE",1)]
    [InlineData("version","UNSUPPORTED_EVIDENCE",0)]
    public async Task InspectsBibliographicEvidenceWithoutScientificApproval(string scenario,string expected,int calls)
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_COLLECTIVE_SCIENCE_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            var now=DateTimeOffset.UtcNow;
            long knowledgeId;
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                db.ResearchPublications.Add(new ResearchPublicationRecord{Doi="10.1234/inspection",Title="Study of drawdown",AuthorsJson="[]",DiscoveredUtc=now});
                var knowledge=new ResearchKnowledgeRecord{Doi="10.1234/inspection",Category="RISK",Term="Drawdown",Evidence="drawdown",ExtractedUtc=now,
                    ExtractorVersion=scenario=="version"?"2":"1"};
                db.ResearchKnowledge.Add(knowledge);
                await db.SaveChangesAsync();
                knowledgeId=knowledge.Id;
            }
            var memoryId=await new RacCollectiveMemoryStore(factory).RegisterAsync("rebeca",knowledgeId,null,default);
            using var handler=new Handler(scenario);
            using var http=new HttpClient(handler);
            var service=new RacCollectiveScientificInspection(factory,new RacCrossrefDoiReader(http));
            var result=await service.InspectAsync(memoryId,default);
            Assert.Equal(memoryId,result.MemoryId);
            Assert.Equal(knowledgeId,result.KnowledgeId);
            Assert.Equal("10.1234/inspection",result.Doi);
            Assert.Equal(expected,result.BibliographicStatus);
            Assert.Equal("SOURCE_EXISTS",result.Classification.SourceStatus);
            Assert.Equal("NOT_ESTABLISHED",result.Classification.ScientificStatus);
            Assert.Equal("NOT_ESTABLISHED",result.Classification.ReviewStatus);
            Assert.False(result.Classification.SharingAuthorized);
            Assert.False(result.Classification.TradingAuthorized);
            Assert.Equal(calls,handler.Calls);
            foreach(var missing in new[]{Guid.Empty,Guid.NewGuid()})
                Assert.Equal("SOURCE_MISSING",(await service.InspectAsync(missing,default)).BibliographicStatus);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.InspectAsync(memoryId,new CancellationToken(true)));
            Assert.Equal(calls,handler.Calls);
            await using var check=new RacDbContext(options);
            Assert.Equal(1,await check.CollectiveMemory.CountAsync());
            Assert.False(await check.CollectiveMemoryReviews.AnyAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}
