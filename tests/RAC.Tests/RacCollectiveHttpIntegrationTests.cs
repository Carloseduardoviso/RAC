using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveHttpIntegrationTests
{
    [Fact]
    public async Task RealHttpBearerPolicyBindsAgentAndPreservesReviewAndTradingLocks()
    {
        if(!OperatingSystem.IsWindows()) return;
        var cs=@"Server=(localdb)\MSSQLLocalDB;Database=RAC_HTTP_AUTH_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True";
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
        await using var db=new RacDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            var now=DateTimeOffset.UtcNow;
            db.ResearchPublications.Add(new RAC.Domain.ResearchPublicationRecord {Doi="10.1234/http-consensus",Title="Synthetic HTTP fixture",AuthorsJson="[]",DiscoveredUtc=now});
            var knowledge=new RAC.Domain.ResearchKnowledgeRecord {Doi="10.1234/http-consensus",Category="METHOD",Term="Fixture",Evidence="Synthetic evidence",ExtractedUtc=now};
            db.ResearchKnowledge.Add(knowledge);
            await db.SaveChangesAsync();
            var fixtureFactory=new FixtureFactory(options);
            var fixtureMemory=await new RacCollectiveMemoryStore(fixtureFactory).RegisterAsync("rebeca",knowledge.Id,null,default);
            var ana=await db.OrganizationMembers.SingleAsync(x=>x.Id=="ana");
            ana.State="ACTIVE";
            await db.SaveChangesAsync();
            var builder=WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(cs));
            builder.Services.AddRacAgentAuthentication();
            await using var app=builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapRacAgentAuthentication();
            await app.StartAsync();
            try
            {
                using var http=new HttpClient {BaseAddress=new Uri(app.Urls.Single())};
                var memoryId=Guid.NewGuid();
                var path=$"/api/agents/me/collective-reviews/{memoryId}";
                var replay=$"/api/agents/me/collective-replay/{memoryId}";
                using(var anonymous=await http.PostAsJsonAsync(path,new {EvidenceId="execution:unverified",Approved=true}))
                    Assert.Equal(HttpStatusCode.Unauthorized,anonymous.StatusCode);
                http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer","racag1.invalid.invalid");
                using(var invalid=await http.PostAsJsonAsync(path,new {EvidenceId="execution:unverified",Approved=true}))
                    Assert.Equal(HttpStatusCode.Unauthorized,invalid.StatusCode);
                using var scope=app.Services.CreateScope();
                var store=scope.ServiceProvider.GetRequiredService<RacAgentCredentialStore>();
                var issued=await store.IssueAsync("ana",30,default);
                http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",issued.Token);
                using(var queue=await http.GetAsync("/api/agents/me/collective-review-queue"))
                    Assert.Equal(HttpStatusCode.OK,queue.StatusCode);
                using(var review=await http.PostAsJsonAsync(path,new {EvidenceId="execution:unverified",Approved=true}))
                {
                    Assert.Equal(HttpStatusCode.Conflict,review.StatusCode);
                    using var body=System.Text.Json.JsonDocument.Parse(await review.Content.ReadAsStringAsync());
                    Assert.Equal("ana",body.RootElement.GetProperty("reviewerId").GetString());
                    Assert.False(body.RootElement.GetProperty("eligibleForResearchSharing").GetBoolean());
                    Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                }
                using(var inspection=await http.PostAsJsonAsync(replay,new {EvidenceId="execution:unverified"}))
                {
                    Assert.Equal(HttpStatusCode.OK,inspection.StatusCode);
                    using var body=System.Text.Json.JsonDocument.Parse(await inspection.Content.ReadAsStringAsync());
                    Assert.Equal("SOURCE_MISSING",body.RootElement.GetProperty("classification").GetProperty("sourceStatus").GetString());
                    Assert.False(body.RootElement.GetProperty("eligibleForResearchSharing").GetBoolean());
                    Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                }
                using(var bibliography=await http.PostAsJsonAsync($"/api/agents/me/collective-bibliography/{memoryId}",new {EvidenceId="knowledge:0"}))
                {
                    Assert.Equal(HttpStatusCode.OK,bibliography.StatusCode);
                    using var body=System.Text.Json.JsonDocument.Parse(await bibliography.Content.ReadAsStringAsync());
                    Assert.Equal("SOURCE_NOT_BOUND",body.RootElement.GetProperty("diagnostic").GetProperty("bibliographicStatus").GetString());
                    Assert.False(body.RootElement.GetProperty("eligibleForResearchSharing").GetBoolean());
                    Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                }
                using(var assessment=await http.PostAsJsonAsync($"/api/agents/me/scientific-assessment/{memoryId}",new {EvidenceId="knowledge:0",Assessment=new {Hypothesis="test",Methodology="test",DatasetReference="test",Results="test",Limitations="test",IndependentReplicationReference="test",RacApplicability="test"}}))
                {
                    Assert.Equal(HttpStatusCode.Conflict,assessment.StatusCode);
                    using var body=System.Text.Json.JsonDocument.Parse(await assessment.Content.ReadAsStringAsync());
                    Assert.Equal("SOURCE_NOT_BOUND",body.RootElement.GetProperty("state").GetString());
                    Assert.Equal(8,body.RootElement.GetProperty("diagnostic").GetProperty("criteria").GetArrayLength());
                    Assert.False(body.RootElement.GetProperty("diagnostic").GetProperty("scientificValidated").GetBoolean());
                    Assert.False(body.RootElement.GetProperty("eligibleForResearchSharing").GetBoolean());
                    Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                }
                using(var integrated=await http.PostAsJsonAsync($"/api/agents/me/scientific-replay/{memoryId}",new {EvidenceId="execution:wrong",Assessment=new {Hypothesis="h",Methodology="m",DatasetReference="d",Results="r",Limitations="l",IndependentReplicationReference="i",RacApplicability="a"}}))
                {
                    Assert.Equal(HttpStatusCode.Conflict,integrated.StatusCode);
                    using var body=System.Text.Json.JsonDocument.Parse(await integrated.Content.ReadAsStringAsync());
                    Assert.Equal("SOURCE_NOT_BOUND",body.RootElement.GetProperty("state").GetString());
                    Assert.False(body.RootElement.GetProperty("diagnostic").GetProperty("assessment").GetProperty("scientificValidated").GetBoolean());
                    Assert.Equal("NOT_ESTABLISHED",body.RootElement.GetProperty("diagnostic").GetProperty("replay").GetProperty("replayStatus").GetString());
                    Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                }
                var consensusPath=$"/api/agents/me/scientific-consensus/{fixtureMemory}?evidenceId=knowledge:{knowledge.Id}";
                using(var audit=await http.PostAsJsonAsync($"/api/agents/me/scientific-assessments/{fixtureMemory}",new {EvidenceId="knowledge:"+knowledge.Id,Assessment=new {Hypothesis="h",Methodology="m",DatasetReference="d",Results="r",Limitations="l",IndependentReplicationReference="i",RacApplicability="a"}}))
                    Assert.Equal(HttpStatusCode.Created,audit.StatusCode);
                using(var consensus=await http.GetAsync(consensusPath))
                {
                    Assert.Equal(HttpStatusCode.OK,consensus.StatusCode);
                    using var body=System.Text.Json.JsonDocument.Parse(await consensus.Content.ReadAsStringAsync());
                    Assert.Equal("PENDING_REVIEWERS",body.RootElement.GetProperty("state").GetString());
                    Assert.Equal(2,body.RootElement.GetProperty("missingReviewers").GetArrayLength());
                    Assert.False(body.RootElement.GetProperty("sharingAuthorized").GetBoolean());
                    Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                }
                Assert.True(await store.RevokeAsync("ana",issued.Id,default));
                using(var revokedConsensus=await http.GetAsync(consensusPath)) Assert.Equal(HttpStatusCode.Unauthorized,revokedConsensus.StatusCode);
                using(var revoked=await http.PostAsJsonAsync(path,new {EvidenceId="execution:unverified",Approved=true}))
                    Assert.Equal(HttpStatusCode.Unauthorized,revoked.StatusCode);
                Assert.False(await db.CollectiveMemoryReviews.AnyAsync());
                Assert.False(await db.TestnetOrders.AnyAsync());
            }
            finally { await app.StopAsync(); }
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
    private sealed class FixtureFactory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext> { public RacDbContext CreateDbContext()=>new(options); }
}
