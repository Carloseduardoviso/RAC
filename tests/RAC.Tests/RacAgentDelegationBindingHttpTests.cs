using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using static RAC.Api.Security.RacAgentDelegationPreflight;

namespace RAC.Tests;

public sealed class RacAgentDelegationBindingHttpTests
{
    [Fact]
    public async Task RealAgentAuthenticationBindsExistingTaskAndScopeWithoutGrantingPermission()
    {
        if(!OperatingSystem.IsWindows())return;
        var cs=@"Server=(localdb)\MSSQLLocalDB;Database=RAC_DELEGATION_HTTP_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True";
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
        await using var db=new RacDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            var builder=WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(cs));
            builder.Services.AddRacAuthentication(true);
            builder.Services.AddRacAgentAuthentication();
            await using var app=builder.Build();
            app.UseRacSecurity();
            var factory=app.Services.GetRequiredService<IDbContextFactory<RacDbContext>>();
            var row=ResearchExperimentPlan.Build(["BTCUSDT"])[0];
            var month=new DateOnly(2026,5,1);
            var source=new string('A',64);
            var engine=ResearchEngineCatalog.Current.Id;
            await new ResearchQuantitativeExecutionStore(factory).SaveAsync(row,source,month,engine,new(0,0,0,0,null,0,false),DateTimeOffset.UtcNow,default);
            var execution=ResearchExperimentExecutionIdentity.Create(row,source,month,engine);
            var memory=await new RacCollectiveMemoryStore(factory).RegisterAsync("ana",null,execution,default);
            var task=Guid.NewGuid();
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=task,Leader="ana",Specialist="rebeca",Description="COLLECTIVE_REVIEW:"+memory.ToString("D"),
                Status="Pending",UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            var leases=new RacAgentHomologationStore(factory);
            var credentials=new RacAgentCredentialStore(factory);
            foreach(var id in new[]{"ana","rebeca","carlos"})await leases.StartAsync(id,5,default);
            var ana=await credentials.IssueAsync("ana",1,default);
            var rebeca=await credentials.IssueAsync("rebeca",1,default);
            await credentials.IssueAsync("carlos",1,default);
            var binder=new RacAgentDelegationBinding(factory,TimeProvider.System);
            app.MapPost("/test/delegation",async (Proposal proposal,Microsoft.AspNetCore.Http.HttpContext context,CancellationToken ct)=>
                Microsoft.AspNetCore.Http.Results.Ok(await binder.ValidateAsync(context.User,proposal,ct))).RequireAuthorization("RacAgentCollectiveReview");
            // Rotate only the exact synthetic caller credential after bearer
            // authentication has completed, before the binder checks SQL.
            // No token is serialized; the test retains the replacement in memory.
            RacAgentCredentialStore.IssuedCredential? replacement=null;
            app.MapPost("/test/delegation/rotate-before-bind",async (Proposal proposal,
                Microsoft.AspNetCore.Http.HttpContext context,CancellationToken ct)=>
            {
                replacement=await credentials.IssueAsync("ana",1,ct);
                return Microsoft.AspNetCore.Http.Results.Ok(await binder.ValidateAsync(context.User,proposal,ct));
            }).RequireAuthorization("RacAgentCollectiveReview");
            await app.StartAsync();
            try
            {
                using var client=new HttpClient{BaseAddress=new Uri(app.Urls.Single())};
                var proposal=new Proposal(task.ToString("D"),memory.ToString("D"),new("ana","COORDINATION"),
                    new("rebeca","RESEARCH"),new("carlos","RISK"),RacAgentCompetencies.CollectiveReview,DateTimeOffset.UtcNow.AddMinutes(1));
                client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
                using(var denied=await client.PostAsJsonAsync("/test/delegation",proposal))
                    Assert.Equal(HttpStatusCode.Unauthorized,denied.StatusCode);
                client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",rebeca.Token);
                Assert.Equal("REQUESTER_MISMATCH",(await Submit(client,proposal)).Reason);
                client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",ana.Token);
                var accepted=await Submit(client,proposal);
                Assert.Equal("INDEPENDENT_REVIEW_PENDING",accepted.Reason);
                Assert.True(accepted.CanSubmitForReview);
                Assert.False(accepted.GrantsPermission);
                Assert.False(accepted.TradingAuthorized);
                Assert.Equal("TASK_SCOPE_MISMATCH",(await Submit(client,proposal with {ScopeId=Guid.NewGuid().ToString("D")})).Reason);
                Assert.Equal("SCOPE_EXCEEDS_ACTIVE_LEASE",(await Submit(client,proposal with {ExpiresAt=DateTimeOffset.UtcNow.AddMinutes(10)})).Reason);
                using(var rotated=await client.PostAsJsonAsync("/test/delegation/rotate-before-bind",proposal))
                {
                    Assert.Equal(HttpStatusCode.OK,rotated.StatusCode);
                    var stale=(await rotated.Content.ReadFromJsonAsync<Result>())!;
                    AssertCredentialInvalid(stale);
                }
                Assert.NotNull(replacement);
                AssertCredentialInvalid(await binder.ValidateAsync(Principal(rebeca.Id.ToString("D")),proposal,default));
                client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",replacement!.Token);
                var current=await Submit(client,proposal);
                Assert.Equal("INDEPENDENT_REVIEW_PENDING",current.Reason);
                Assert.True(current.CanSubmitForReview);
                Assert.False(current.GrantsPermission);
                Assert.False(current.TradingAuthorized);
                await leases.StopAsync("carlos",default);
                Assert.Equal("SCOPE_EXCEEDS_ACTIVE_LEASE",(await Submit(client,proposal)).Reason);
                Assert.Equal("Pending",(await db.AgentTasks.AsNoTracking().SingleAsync()).Status);
                Assert.False(await db.Orders.AnyAsync());
                Assert.False(await db.TestnetOrders.AnyAsync());
            }
            finally{await app.StopAsync();}
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }

    private sealed class UnreachableFactory:IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>throw new InvalidOperationException("Malformed credential claim reached database.");
    }

    private static ClaimsPrincipal Principal(params string[] credentialClaims)
    {
        var claims=new List<Claim>{
            new("rac_agent_id","ana"),new(ClaimTypes.NameIdentifier,"ana"),
            new(ClaimTypes.Role,"COORDINATION"),new("rac_agent_authenticated","true"),
            new("rac_agent_capability",RacAgentCompetencies.CollectiveReview)
        };
        claims.AddRange(credentialClaims.Select(x=>new Claim("rac_agent_credential_id",x)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims,RacAgentAuthentication.Scheme));
    }

    [Theory]
    [InlineData("MISSING")]
    [InlineData("EMPTY")]
    [InlineData("UPPERCASE")]
    [InlineData("NONCANONICAL")]
    [InlineData("DUPLICATE")]
    [InlineData("MALFORMED")]
    public async Task Noncanonical_or_ambiguous_credential_claim_is_rejected_before_any_database_access(string kind)
    {
        var value="abcdef01-abcd-1234-5678-abcdef012345";
        string[] claims=kind switch
        {
            "MISSING"=>[],
            "EMPTY"=>[Guid.Empty.ToString("D")],
            "UPPERCASE"=>[value.ToUpperInvariant()],
            "NONCANONICAL"=>[value.Replace("-","",StringComparison.Ordinal)],
            "DUPLICATE"=>[value,value],
            _=>["not-a-guid"]
        };
        var proposal=new Proposal(Guid.NewGuid().ToString("D"),Guid.NewGuid().ToString("D"),
            new("ana","COORDINATION"),new("rebeca","RESEARCH"),new("carlos","RISK"),
            RacAgentCompetencies.CollectiveReview,DateTimeOffset.UtcNow.AddMinutes(1));
        var result=await new RacAgentDelegationBinding(new UnreachableFactory(),TimeProvider.System)
            .ValidateAsync(Principal(claims),proposal,default);
        AssertCredentialInvalid(result);
    }

    private static void AssertCredentialInvalid(Result result)
    {
        Assert.Equal("REQUESTER_CREDENTIAL_INVALID",result.Reason);
        Assert.False(result.CanSubmitForReview);
        Assert.True(result.RequiresIndependentReview);
        Assert.False(result.GrantsPermission);
        Assert.False(result.TradingAuthorized);
    }

    private static async Task<Result> Submit(HttpClient client,Proposal proposal)
    {
        using var reply=await client.PostAsJsonAsync("/test/delegation",proposal);
        Assert.Equal(HttpStatusCode.OK,reply.StatusCode);
        return (await reply.Content.ReadFromJsonAsync<Result>())!;
    }
}
