using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using RAC.Api.Security;
using RAC.Infrastructure;

namespace RAC.Tests;
public sealed class RacCollectiveQueueEndpointTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }
    private static ClaimsPrincipal Agent(string id,string role,string scheme="RacAgent") => new(new ClaimsIdentity(new[]{new Claim("rac_agent_id",id),new Claim("rac_agent_authenticated","true"),new Claim(ClaimTypes.NameIdentifier,id),new Claim(ClaimTypes.Role,role)},scheme));
    [Fact]
    public async Task QueueRequiresAgentPolicyAndRejectsUnauthorizedRoles()
    {
        var builder=WebApplication.CreateBuilder();
        builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=Unused;Integrated Security=True"));
        builder.Services.AddRacAgentAuthentication();
        await using var app=builder.Build();
        app.MapRacAgentAuthentication();
        var route=Assert.Single(((IEndpointRouteBuilder)app).DataSources.SelectMany(x=>x.Endpoints).OfType<RouteEndpoint>(),x=>x.RoutePattern.RawText=="/api/agents/me/collective-review-queue");
        Assert.Equal("RacAgentCollectiveReview",route.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(new[]{"GET"},route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
        var scientificPost=Assert.Single(((IEndpointRouteBuilder)app).DataSources.SelectMany(x=>x.Endpoints).OfType<RouteEndpoint>(),x=>x.RoutePattern.RawText=="/api/agents/me/scientific-assessments/{memoryId:guid}" && x.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains("POST"));
        Assert.Equal("RacAgentScientificAssessment",scientificPost.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        var scientificGet=Assert.Single(((IEndpointRouteBuilder)app).DataSources.SelectMany(x=>x.Endpoints).OfType<RouteEndpoint>(),x=>x.RoutePattern.RawText=="/api/agents/me/scientific-assessments/{memoryId:guid}" && x.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains("GET"));
        Assert.Equal("RacAgentCollectiveReview",scientificGet.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        foreach(var p in new[]{new ClaimsPrincipal(),Agent("ana","COORDINATION","Cookies")})
            Assert.Equal(401,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadCollectiveQueueAsync(p,null!,default)).StatusCode);
        foreach(var p in new[]{Agent("daniel","COORDINATION"),Agent("ana","RISK"),Agent("carlos","RESEARCH")})
            Assert.Equal(403,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadCollectiveQueueAsync(p,null!,default)).StatusCode);
        Assert.Equal(400,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadCollectiveQueueAsync(Agent("ana","COORDINATION"),null!,default,501)).StatusCode);
    }
    [Fact]
    public async Task DatabaseRechecksActiveStateAndLeadershipRole()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_QUEUE_TEST_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options)) { await db.Database.MigrateAsync(); }
            var reader=new RacCollectiveMemoryReader(new Factory(options));
            foreach(var pair in new[]{("ana","COORDINATION"),("rebeca","RESEARCH"),("carlos","RISK")})
            {
                var principal=Agent(pair.Item1,pair.Item2);
                Assert.Equal(403,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadCollectiveQueueAsync(principal,reader,default)).StatusCode);
                var identity=(ClaimsIdentity)principal.Identity!;
                var unknown=new Claim("rac_agent_credential_id",Guid.NewGuid().ToString("D"));
                identity.AddClaim(unknown);
                identity.AddClaim(new Claim("rac_agent_capability",RacAgentCompetencies.CollectiveReview));
                Assert.Equal(403,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadCollectiveQueueAsync(principal,reader,default)).StatusCode);
                var factory=new Factory(options);
                await new RacAgentHomologationStore(factory).StartAsync(pair.Item1,5,default);
                var issued=await new RacAgentCredentialStore(factory).IssueAsync(pair.Item1,1,default);
                // A current credential cannot authorize an unknown or duplicate ID claim.
                Assert.Equal(403,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadCollectiveQueueAsync(principal,reader,default)).StatusCode);
                identity.AddClaim(new Claim("rac_agent_credential_id",issued.Id.ToString("D")));
                Assert.Equal(403,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadCollectiveQueueAsync(principal,reader,default)).StatusCode);
                identity.RemoveClaim(Assert.Single(identity.FindAll("rac_agent_credential_id"),x=>x.Value==unknown.Value));
                Assert.Equal(200,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadCollectiveQueueAsync(principal,reader,default)).StatusCode);
                await using(var db=new RacDbContext(options)) { var member=await db.OrganizationMembers.SingleAsync(x=>x.Id==pair.Item1); member.State="PAUSED"; await db.SaveChangesAsync(); }
                Assert.Equal(403,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadCollectiveQueueAsync(principal,reader,default)).StatusCode);
            }
        }
        finally { await using var db=new RacDbContext(options); await db.Database.EnsureDeletedAsync(); }
    }
    [Fact]
    public async Task ReviewRequestBindsIdentityAndFailsClosedWithoutVerifiedEvidence()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_REVIEW_REQUEST_TEST_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options)) { await db.Database.MigrateAsync(); }
            var reader=new RacCollectiveReviewBinding(new Factory(options));
            var memoryId=Guid.NewGuid();
            var request=new RacAgentAuthentication.CollectiveReviewRequest("unverified-evidence",true);
            var principal=Agent("ana","COORDINATION");
            Assert.Equal(401,((IStatusCodeHttpResult)await RacAgentAuthentication.RequestCollectiveReviewAsync(memoryId,request,new ClaimsPrincipal(),reader,default)).StatusCode);
            Assert.Equal(403,((IStatusCodeHttpResult)await RacAgentAuthentication.RequestCollectiveReviewAsync(memoryId,request,Agent("daniel","COORDINATION"),reader,default)).StatusCode);
            Assert.Equal(403,((IStatusCodeHttpResult)await RacAgentAuthentication.RequestCollectiveReviewAsync(memoryId,request,principal,reader,default)).StatusCode);
            await using(var db=new RacDbContext(options)) { var member=await db.OrganizationMembers.SingleAsync(x=>x.Id=="ana"); member.State="ACTIVE"; await db.SaveChangesAsync(); }
            Assert.Equal(400,((IStatusCodeHttpResult)await RacAgentAuthentication.RequestCollectiveReviewAsync(memoryId,new("",true),principal,reader,default)).StatusCode);
            var replayRequest=new RacAgentAuthentication.CollectiveReplayRequest("execution:wrong");
            Assert.Equal(401,((IStatusCodeHttpResult)await RacAgentAuthentication.InspectCollectiveReplayAsync(memoryId,replayRequest,new ClaimsPrincipal(),reader,default)).StatusCode);
            Assert.Equal(403,((IStatusCodeHttpResult)await RacAgentAuthentication.InspectCollectiveReplayAsync(memoryId,replayRequest,Agent("daniel","COORDINATION"),reader,default)).StatusCode);
            Assert.Equal(400,((IStatusCodeHttpResult)await RacAgentAuthentication.InspectCollectiveReplayAsync(Guid.Empty,replayRequest,principal,reader,default)).StatusCode);
            var replayResult=await RacAgentAuthentication.InspectCollectiveReplayAsync(memoryId,replayRequest,principal,reader,default);
            Assert.Equal(200,((IStatusCodeHttpResult)replayResult).StatusCode);
            using(var replayJson=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(((IValueHttpResult)replayResult).Value)))
            {
                Assert.Equal("ana",replayJson.RootElement.GetProperty("reviewerId").GetString());
                Assert.Equal("SOURCE_MISSING",replayJson.RootElement.GetProperty("classification").GetProperty("SourceStatus").GetString());
                Assert.False(replayJson.RootElement.GetProperty("eligibleForResearchSharing").GetBoolean());
                Assert.False(replayJson.RootElement.GetProperty("tradingAuthorized").GetBoolean());
            }
            var result=await RacAgentAuthentication.RequestCollectiveReviewAsync(memoryId,request,principal,reader,default);
            Assert.Equal(409,((IStatusCodeHttpResult)result).StatusCode);
            var json=System.Text.Json.JsonSerializer.Serialize(((IValueHttpResult)result).Value);
            using var document=System.Text.Json.JsonDocument.Parse(json);
            Assert.Equal("ana",document.RootElement.GetProperty("reviewerId").GetString());
            Assert.Equal("EVIDENCE_NOT_VERIFIED",document.RootElement.GetProperty("state").GetString());
            Assert.False(document.RootElement.GetProperty("sourceBound").GetBoolean());
            Assert.Equal("SOURCE_MISSING",document.RootElement.GetProperty("classification").GetProperty("SourceStatus").GetString());
            Assert.Equal("NOT_ESTABLISHED",document.RootElement.GetProperty("classification").GetProperty("ScientificStatus").GetString());
            Assert.False(document.RootElement.GetProperty("eligibleForResearchSharing").GetBoolean());
            Assert.False(document.RootElement.GetProperty("tradingAuthorized").GetBoolean());
            await using var check=new RacDbContext(options);
            Assert.False(await check.CollectiveMemoryReviews.AnyAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally { await using var db=new RacDbContext(options); await db.Database.EnsureDeletedAsync(); }
    }
}
