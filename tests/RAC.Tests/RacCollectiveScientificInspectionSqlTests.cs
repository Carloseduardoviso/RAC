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
        public TaskCompletionSource Started {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            if(scenario=="concurrent") { Started.TrySetResult(); await Release.Task.WaitAsync(ct); }
            Assert.Equal(HttpMethod.Get,request.Method);
            Assert.Equal("api.crossref.org",request.RequestUri!.Host);
            Assert.Null(request.Headers.Authorization);
            var doi=scenario=="doi"?"10.1234/other":"10.1234/inspection";
            var title=scenario=="title"?"Study of markets":"Study of drawdown";
            return new HttpResponseMessage(scenario=="http"?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK)
            {
                RequestMessage=request,
                Content=new StringContent(JsonSerializer.Serialize(new{message=new{DOI=doi,title=new[]{title}}}))
            };
        }
    }

    [Theory]
    [InlineData("valid","TITLE_MENTION_REPRODUCED",1)]
    [InlineData("title","TITLE_MENTION_NOT_REPRODUCED",1)]
    [InlineData("doi","METADATA_UNAVAILABLE",1)]
    [InlineData("http","METADATA_UNAVAILABLE",1)]
    [InlineData("version","UNSUPPORTED_EVIDENCE",0)]
    [InlineData("concurrent","SOURCE_NOT_BOUND",1)]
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
            var binding=new RacCollectiveReviewBinding(factory);            if(scenario=="concurrent")
            {
                await using(var activateDb=new RacDbContext(options))
                {
                    var ana=await activateDb.OrganizationMembers.SingleAsync(x=>x.Id=="ana");
                    ana.State="ACTIVE";
                    await activateDb.SaveChangesAsync();
                }
                var inspectionTask=binding.InspectBoundBibliographyAsync(memoryId,"ana","knowledge:"+knowledgeId,service,default);
                await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await using(var concurrentDb=new RacDbContext(options))
                {
                    var concurrentSource=await concurrentDb.ResearchKnowledge.SingleAsync(x=>x.Id==knowledgeId);
                    concurrentSource.Evidence+=" changed while Crossref request was pending";
                    await concurrentDb.SaveChangesAsync();
                }
                handler.Release.TrySetResult();
                Assert.Null(await inspectionTask);
                Assert.Equal(1,handler.Calls);
                return;
            }
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>binding.InspectBoundBibliographyAsync(memoryId,"ana","knowledge:"+knowledgeId,service,default));
            await using(var db=new RacDbContext(options))
            {
                var ana=await db.OrganizationMembers.SingleAsync(x=>x.Id=="ana");
                ana.State="ACTIVE";
                await db.SaveChangesAsync();
            }
            Assert.Null(await binding.InspectBoundBibliographyAsync(memoryId,"ana","knowledge:0",service,default));
            Assert.Equal(0,handler.Calls);
            var verifier=new RacScientificEvidenceVerifier(binding);
            var assessment=new RAC.Application.RacScientificReviewChecklist.Assessment("h","m","d","r","l","i","a");
            var missingReplay=await verifier.InspectPublicReplayAsync(memoryId,"ana","knowledge:0",assessment,default);
            Assert.Equal("SOURCE_NOT_BOUND",missingReplay.Assessment.State);
            Assert.Equal("SOURCE_MISSING",missingReplay.Replay.SourceStatus);
            var bibliographyReplay=await verifier.InspectPublicReplayAsync(memoryId,"ana","knowledge:"+knowledgeId,assessment,default);
            Assert.Equal("DOCUMENTED_UNVERIFIED",bibliographyReplay.Assessment.State);
            Assert.Equal("NOT_ESTABLISHED",bibliographyReplay.Replay.ReplayStatus);
            Assert.False(bibliographyReplay.Assessment.ScientificValidated);
            Assert.False(bibliographyReplay.Replay.TradingAuthorized);
            var wrongSnapshot=await service.InspectAsync(memoryId,default,new string('0',64));
            Assert.Equal("SOURCE_MISSING",wrongSnapshot.BibliographicStatus);
            Assert.Equal(0,handler.Calls);
            var initialBinding=await binding.ResolveAsync(memoryId,"ana","knowledge:"+knowledgeId,default);
            Assert.NotNull(initialBinding);
            await using(var mutate=new RacDbContext(options))
            {
                var source=await mutate.ResearchKnowledge.SingleAsync(x=>x.Id==knowledgeId);
                var originalEvidence=source.Evidence;
                source.Evidence=originalEvidence+" concurrent mutation";
                await mutate.SaveChangesAsync();
                var changedBinding=await binding.ResolveAsync(memoryId,"ana","knowledge:"+knowledgeId,default);
                Assert.NotEqual(initialBinding,changedBinding);
                source.Evidence=originalEvidence;
                await mutate.SaveChangesAsync();
            }
            var result=await binding.InspectBoundBibliographyAsync(memoryId,"ana","knowledge:"+knowledgeId,service,default);
            Assert.NotNull(result);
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
