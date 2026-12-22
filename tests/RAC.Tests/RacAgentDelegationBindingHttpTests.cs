using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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

    private static async Task<Result> Submit(HttpClient client,Proposal proposal)
    {
        using var reply=await client.PostAsJsonAsync("/test/delegation",proposal);
        Assert.Equal(HttpStatusCode.OK,reply.StatusCode);
        return (await reply.Content.ReadFromJsonAsync<Result>())!;
    }
}
