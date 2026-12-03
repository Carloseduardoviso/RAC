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
                Assert.True(await store.RevokeAsync("ana",issued.Id,default));
                using(var revoked=await http.PostAsJsonAsync(path,new {EvidenceId="execution:unverified",Approved=true}))
                    Assert.Equal(HttpStatusCode.Unauthorized,revoked.StatusCode);
                Assert.False(await db.CollectiveMemoryReviews.AnyAsync());
                Assert.False(await db.TestnetOrders.AnyAsync());
            }
            finally { await app.StopAsync(); }
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
