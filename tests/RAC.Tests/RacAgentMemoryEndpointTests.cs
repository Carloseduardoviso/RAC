using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using RAC.Api.Security;
using RAC.Infrastructure;
using RAC.Domain;

namespace RAC.Tests;

public sealed class RacAgentMemoryEndpointTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    { public RacDbContext CreateDbContext()=>new(options); }
    private static ClaimsPrincipal Agent(string id, string scheme = RacAgentAuthentication.Scheme, string? subject = null) =>
        new(new ClaimsIdentity(new[] { new Claim("rac_agent_id",id), new Claim("rac_agent_authenticated","true"), new Claim(ClaimTypes.NameIdentifier,subject ?? id) },scheme));

    [Fact]
    public async Task RouteRequiresAgentPolicyAndRejectsInvalidIdentities()
    {
        var builder=WebApplication.CreateBuilder();
        builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=Unused;Integrated Security=True"));
        builder.Services.AddRacAgentAuthentication();
        await using var app=builder.Build();
        app.MapRacAgentAuthentication();
        var endpoint=Assert.Single(((IEndpointRouteBuilder)app).DataSources.SelectMany(x=>x.Endpoints).OfType<RouteEndpoint>(),x=>x.RoutePattern.RawText=="/api/agents/me/memory");
        Assert.Equal("RacAgentIndividualMemory",endpoint.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(new[]{"GET"},endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
        var provider=app.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        foreach(var policyName in new[]{"RacAgentIndividualMemory","RacAgentCollectiveReview","RacAgentResearch","RacAgentScientificAssessment"})
        {
            var policy=await provider.GetPolicyAsync(policyName);
            Assert.Equal(new[]{RacAgentAuthentication.Scheme},policy!.AuthenticationSchemes);
            Assert.Contains(policy.Requirements, requirement => requirement is ClaimsAuthorizationRequirement claim && claim.ClaimType=="rac_agent_capability");
        }
        var routes=((IEndpointRouteBuilder)app).DataSources.SelectMany(x=>x.Endpoints).OfType<RouteEndpoint>().ToArray();
        Assert.Equal("RacAgentCoordination",Assert.Single(routes,x=>x.RoutePattern.RawText=="/api/agents/me/coordination/review").Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal("RacAgentRisk",Assert.Single(routes,x=>x.RoutePattern.RawText=="/api/agents/me/risk/review").Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal("RacAgentResearch",Assert.Single(routes,x=>x.RoutePattern.RawText=="/api/agents/me/collective-bibliography/{memoryId:guid}").Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal("RacAgentCollectiveReview",Assert.Single(routes,x=>x.RoutePattern.RawText=="/api/agents/me/collective-review-queue").Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal("RacAgentScientificAssessment",Assert.Single(routes,x=>x.RoutePattern.RawText=="/api/agents/me/scientific-assessments/{memoryId:guid}" && x.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains("POST")).Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        foreach(var principal in new[]{new ClaimsPrincipal(new ClaimsIdentity()),Agent("daniel","Cookies"),Agent("daniel",subject:"carlos")})
            Assert.Equal(401,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadOwnMemoryAsync(principal,null!,default)).StatusCode);
        foreach(var limit in new[]{0,501})
            Assert.Equal(400,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadOwnMemoryAsync(Agent("daniel"),null!,default,limit)).StatusCode);
    }

    [Fact]
    public async Task AuthenticatedIdentityReadsOnlyItsOwnHistory()
    {
        if(!OperatingSystem.IsWindows()) return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_AGENT_MEMORY_TEST_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
        try
        {
            var a=Guid.NewGuid(); var b=Guid.NewGuid();
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                db.AgentMessages.AddRange(new RacAgentMessageRecord{Id=a,CorrelationId=Guid.NewGuid(),Sender="daniel",Recipient="rebeca",Kind="Report",Content="A",CreatedUtc=DateTimeOffset.UtcNow},new RacAgentMessageRecord{Id=b,CorrelationId=Guid.NewGuid(),Sender="carlos",Recipient="ana",Kind="Report",Content="B",CreatedUtc=DateTimeOffset.UtcNow});
                await db.SaveChangesAsync();
            }
            var factory=new Factory(options);
            var reader=new RacIndividualMemoryReader(factory);
            // Daniel is not in the actual IndividualMemoryRead capability matrix.
            Assert.Equal(403,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadOwnMemoryAsync(Agent("daniel"),reader,default)).StatusCode);
            foreach(var pair in new[]{("rebeca","RESEARCH",a),("carlos","RISK",b)})
            {
                await new RacAgentHomologationStore(factory).StartAsync(pair.Item1,5,default);
                var issued=await new RacAgentCredentialStore(factory).IssueAsync(pair.Item1,1,default);
                var principal=Agent(pair.Item1);
                var identity=(ClaimsIdentity)principal.Identity!;
                identity.AddClaim(new Claim(ClaimTypes.Role,pair.Item2));
                identity.AddClaim(new Claim("rac_agent_capability",RacAgentCompetencies.IndividualMemoryRead));
                Assert.Equal(403,((IStatusCodeHttpResult)await RacAgentAuthentication.ReadOwnMemoryAsync(principal,reader,default)).StatusCode);
                identity.AddClaim(new Claim("rac_agent_credential_id",issued.Id.ToString("D")));
                var result=await RacAgentAuthentication.ReadOwnMemoryAsync(principal,reader,default);
                Assert.Equal(200,((IStatusCodeHttpResult)result).StatusCode);
                var snapshot=Assert.IsType<RacIndividualMemoryReader.Snapshot>(((IValueHttpResult)result).Value);
                Assert.Equal(pair.Item1,snapshot.MemberId);
                Assert.Equal(pair.Item3,Assert.Single(snapshot.Messages).Id);
            }
        }
        finally { await using var db=new RacDbContext(options); await db.Database.EnsureDeletedAsync(); }
    }
}
