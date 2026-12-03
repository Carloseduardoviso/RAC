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
            await new RacAgentHomologationStore(fixtureFactory).StartAsync("ana",15,default); // Disposable test DB only.
            await new RacAgentHomologationStore(fixtureFactory).StartAsync("rebeca",15,default); // Research-only endpoint fixture.
            var builder=WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(cs));
            builder.Services.AddRacAuthentication(true);
            builder.Services.AddRacAgentAuthentication();
            await using var app=builder.Build();
            app.UseRacSecurity();
            app.MapRacAuthentication();
            app.MapRacAgentAuthentication();
            await app.StartAsync();
            try
            {
                using var http=new HttpClient {BaseAddress=new Uri(app.Urls.Single())};
                http.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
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
                var rebecaIssued=await store.IssueAsync("rebeca",30,default);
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
                http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",rebecaIssued.Token);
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
                http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",issued.Token);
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
                http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",issued.Token);
                var declarationPath=$"/api/agents/me/independent-reviewer-declarations/{fixtureMemory}";
                var source=await scope.ServiceProvider.GetRequiredService<RacCollectiveReviewBinding>().ResolveAsync(fixtureMemory,"ana","knowledge:"+knowledge.Id,default);
                Assert.NotNull(source);
                var declarationRequest=new {EvidenceId="knowledge:"+knowledge.Id,Declaration=new {ReviewerId="external",SourceSha256=source.ContentSha256,Affiliation="University",ReplicationReference="fixture",AuthoredSource=false,FinancialConflict=false,SupervisoryConflict=false}};
                using(var declaration=await http.PostAsJsonAsync(declarationPath,declarationRequest))
                {
                    Assert.Equal(HttpStatusCode.Created,declaration.StatusCode);
                    using var body=System.Text.Json.JsonDocument.Parse(await declaration.Content.ReadAsStringAsync());
                    Assert.Equal("DECLARED_UNVERIFIED",body.RootElement.GetProperty("state").GetString());
                    Assert.False(body.RootElement.GetProperty("independenceVerified").GetBoolean());
                    Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                }
                using(var history=await http.GetAsync(declarationPath))
                {
                    Assert.Equal(HttpStatusCode.OK,history.StatusCode);
                    using var body=System.Text.Json.JsonDocument.Parse(await history.Content.ReadAsStringAsync());
                    Assert.Equal(1,body.RootElement.GetArrayLength());
                    var row=body.RootElement[0];
                    Assert.Equal("ana",row.GetProperty("submittedBy").GetString());
                    Assert.Equal("DECLARED_UNVERIFIED",row.GetProperty("state").GetString());
                    Assert.False(row.TryGetProperty("declarationJson",out _));
                    Assert.False(row.GetProperty("sharingAuthorized").GetBoolean());
                }
                using(var invalidLimit=await http.GetAsync(declarationPath+"?limit=501")) Assert.Equal(HttpStatusCode.BadRequest,invalidLimit.StatusCode);
                var packetPath=$"/api/agents/me/human-scientific-review-packet/{fixtureMemory}?evidenceId=knowledge:{knowledge.Id}";
                using(var packetResponse=await http.GetAsync(packetPath))
                {
                    Assert.Equal(HttpStatusCode.OK,packetResponse.StatusCode);
                    using var packetBody=System.Text.Json.JsonDocument.Parse(await packetResponse.Content.ReadAsStringAsync());
                    Assert.Equal("BLOCKED",packetBody.RootElement.GetProperty("state").GetString());
                    Assert.False(packetBody.RootElement.GetProperty("scientificValidated").GetBoolean());
                    Assert.False(packetBody.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                }
                using(var wrongPacket=await http.GetAsync($"/api/agents/me/human-scientific-review-packet/{fixtureMemory}?evidenceId=knowledge:0")) Assert.Equal(HttpStatusCode.Conflict,wrongPacket.StatusCode);
                var humanPath=$"/api/research/human-scientific-decisions/{fixtureMemory}";
                const string queuePath="/api/research/human-scientific-queue";
                var reviewPath=$"/api/research/human-scientific-review/{fixtureMemory}?evidenceId=knowledge:{knowledge.Id}";
                using(var agentQueue=await http.GetAsync(queuePath)) Assert.Equal(HttpStatusCode.Unauthorized,agentQueue.StatusCode);
                using(var agentRead=await http.GetAsync(reviewPath)) Assert.Equal(HttpStatusCode.Unauthorized,agentRead.StatusCode);
                var humanRequest=new {EvidenceId="knowledge:"+knowledge.Id,Decision=new {PacketDigest=new string('A',64),Decision="REJECT",Justification="HTTP fixture"}};
                using(var agentDenied=await http.PostAsJsonAsync(humanPath,humanRequest)) Assert.Equal(HttpStatusCode.Unauthorized,agentDenied.StatusCode);
                var password=Guid.NewGuid().ToString("N");
                var hasher=new Microsoft.AspNetCore.Identity.PasswordHasher<RAC.Domain.RacUser>();
                foreach(var role in new[]{RAC.Domain.RacRoles.RiskReviewer,RAC.Domain.RacRoles.Operator})
                {
                    var user=new RAC.Domain.RacUser {UserName="fixture-"+role,NormalizedUserName=("fixture-"+role).ToUpperInvariant(),Role=role,PasswordHash=""};
                    user.PasswordHash=hasher.HashPassword(user,password);
                    db.Users.Add(user);
                }
                await db.SaveChangesAsync();
                using var human=new HttpClient(new HttpClientHandler {UseCookies=true}) {BaseAddress=http.BaseAddress};
                human.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
                using(var anonymousQueue=await human.GetAsync(queuePath)) Assert.Equal(HttpStatusCode.Unauthorized,anonymousQueue.StatusCode);
                using(var anonymousRead=await human.GetAsync(reviewPath)) Assert.Equal(HttpStatusCode.Unauthorized,anonymousRead.StatusCode);
                using(var anonymousHuman=await human.PostAsJsonAsync(humanPath,humanRequest)) Assert.Equal(HttpStatusCode.Unauthorized,anonymousHuman.StatusCode);
                using(var login=await human.PostAsJsonAsync("/api/auth/login",new {UserName="fixture-Operator",Password=password})) Assert.Equal(HttpStatusCode.OK,login.StatusCode);
                using(var operatorQueue=await human.GetAsync(queuePath)) Assert.Equal(HttpStatusCode.Forbidden,operatorQueue.StatusCode);
                using(var operatorRead=await human.GetAsync(reviewPath)) Assert.Equal(HttpStatusCode.Forbidden,operatorRead.StatusCode);
                using(var denied=await human.PostAsJsonAsync(humanPath,humanRequest)) Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
                using(var login=await human.PostAsJsonAsync("/api/auth/login",new {UserName="fixture-RiskReviewer",Password=password})) Assert.Equal(HttpStatusCode.OK,login.StatusCode);
                human.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
                using(var csrf=await human.PostAsJsonAsync(humanPath,humanRequest)) Assert.Equal(HttpStatusCode.Forbidden,csrf.StatusCode);
                human.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
                using(var staleHuman=await human.PostAsJsonAsync(humanPath,humanRequest)) Assert.Equal(HttpStatusCode.Conflict,staleHuman.StatusCode);
                Assert.False(await db.HumanScientificDecisions.AnyAsync());
                foreach(var reviewer in new[]{"rebeca","carlos"})
                {
                    var member=await db.OrganizationMembers.SingleAsync(x=>x.Id==reviewer);
                    member.State="ACTIVE";
                }
                await db.SaveChangesAsync();
                var bindingService=new RacCollectiveReviewBinding(fixtureFactory);
                var assessmentStore=new RacScientificAssessmentStore(fixtureFactory);
                foreach(var reviewer in new[]{"rebeca","carlos"})
                {
                    var bound=await bindingService.ResolveAsync(fixtureMemory,reviewer,"knowledge:"+knowledge.Id,default);
                    Assert.NotNull(bound);
                    await assessmentStore.RecordAsync(bound,new RAC.Application.RacScientificReviewChecklist.Assessment("h","m","d","r","l","i","a"),"DOCUMENTED_UNVERIFIED",default);
                }
                var ready=await new RacHumanScientificReviewInspection(fixtureFactory).PrepareAsync(fixtureMemory,"ana","knowledge:"+knowledge.Id,default);
                Assert.Equal("HUMAN_INSPECTION_REQUIRED",ready!.State);
                using(var queue=await human.GetAsync(queuePath))
                {
                    Assert.Equal(HttpStatusCode.OK,queue.StatusCode);
                    Assert.True(queue.Headers.CacheControl!.NoStore);
                    using var body=System.Text.Json.JsonDocument.Parse(await queue.Content.ReadAsStringAsync());
                    Assert.Contains(body.RootElement.EnumerateArray(),row=>row.GetProperty("memoryId").GetGuid()==fixtureMemory && row.GetProperty("evidenceId").GetString()=="knowledge:"+knowledge.Id);
                    Assert.True(body.RootElement.GetArrayLength()<=100);
                }
                string? reviewedDigest;
                using(var review=await human.GetAsync(reviewPath))
                {
                    Assert.Equal(HttpStatusCode.OK,review.StatusCode);
                    Assert.True(review.Headers.CacheControl!.NoStore);
                    using var body=System.Text.Json.JsonDocument.Parse(await review.Content.ReadAsStringAsync());
                    var root=body.RootElement;
                    reviewedDigest=root.GetProperty("packet").GetProperty("digest").GetString();
                    Assert.Equal(ready.Digest,reviewedDigest);
                    Assert.Equal(3,root.GetProperty("assessments").GetArrayLength());
                    Assert.Single(root.GetProperty("declarations").EnumerateArray());
                    Assert.Equal(64,root.GetProperty("sourceSha256").GetString()!.Length);
                    Assert.False(root.GetProperty("packet").GetProperty("tradingAuthorized").GetBoolean());
                    Assert.False(root.GetProperty("packet").GetProperty("sharingAuthorized").GetBoolean());
                    Assert.False(root.GetProperty("packet").GetProperty("scientificValidated").GetBoolean());
                }
                using(var missing=await human.GetAsync($"/api/research/human-scientific-review/{fixtureMemory}?evidenceId=knowledge:0")) Assert.Equal(HttpStatusCode.NotFound,missing.StatusCode);
                Assert.False(await db.HumanScientificDecisions.AnyAsync());
                var authorizedRequest=new {EvidenceId="knowledge:"+knowledge.Id,Decision=new {PacketDigest=reviewedDigest,Decision="ACCEPT_FOR_FURTHER_REVIEW",Justification="Synthetic HTTP review"}};
                using(var recorded=await human.PostAsJsonAsync(humanPath,authorizedRequest))
                {
                    Assert.Equal(HttpStatusCode.Created,recorded.StatusCode);
                    using var body=System.Text.Json.JsonDocument.Parse(await recorded.Content.ReadAsStringAsync());
                    Assert.Equal("HUMAN_REVIEW_ACCEPTANCE_RECORDED",body.RootElement.GetProperty("state").GetString());
                    Assert.False(body.RootElement.GetProperty("scientificValidated").GetBoolean());
                    Assert.False(body.RootElement.GetProperty("sharingAuthorized").GetBoolean());
                    Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                }
                using(var duplicate=await human.PostAsJsonAsync(humanPath,authorizedRequest)) Assert.Equal(HttpStatusCode.Conflict,duplicate.StatusCode);
                Assert.Equal(1,await db.HumanScientificDecisions.CountAsync());
                using(var history=await human.GetAsync(reviewPath))
                {
                    Assert.Equal(HttpStatusCode.OK,history.StatusCode);
                    using var body=System.Text.Json.JsonDocument.Parse(await history.Content.ReadAsStringAsync());
                    var decision=Assert.Single(body.RootElement.GetProperty("decisions").EnumerateArray());
                    Assert.Equal(reviewedDigest,decision.GetProperty("packetDigest").GetString());
                    Assert.Equal("ACCEPT_FOR_FURTHER_REVIEW",decision.GetProperty("decision").GetString());
                }
                var humanUser=await db.Users.SingleAsync(x=>x.UserName=="fixture-RiskReviewer");
                humanUser.Enabled=false;
                await db.SaveChangesAsync();
                using(var disabledQueue=await human.GetAsync(queuePath)) Assert.Equal(HttpStatusCode.Unauthorized,disabledQueue.StatusCode);
                using(var disabledRead=await human.GetAsync(reviewPath)) Assert.Equal(HttpStatusCode.Unauthorized,disabledRead.StatusCode);
                using(var disabled=await human.PostAsJsonAsync(humanPath,authorizedRequest)) Assert.Equal(HttpStatusCode.Unauthorized,disabled.StatusCode);
                Assert.True(await store.RevokeAsync("ana",issued.Id,default));
                using(var revokedPacket=await http.GetAsync(packetPath)) Assert.Equal(HttpStatusCode.Unauthorized,revokedPacket.StatusCode);
                using(var revokedHistory=await http.GetAsync(declarationPath)) Assert.Equal(HttpStatusCode.Unauthorized,revokedHistory.StatusCode);
                using(var revokedDeclaration=await http.PostAsJsonAsync(declarationPath,declarationRequest)) Assert.Equal(HttpStatusCode.Unauthorized,revokedDeclaration.StatusCode);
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
