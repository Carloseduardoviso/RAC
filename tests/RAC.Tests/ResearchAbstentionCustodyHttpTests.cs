using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api;
using RAC.Api.Security;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RAC.Tests;

public sealed class ResearchAbstentionCustodyHttpTests
{
    private const string Path="/api/ana/research/custody-incidents";
    private const string Reason="Recovered custody evidence reviewed.";
    private static HttpClient Client(Uri address)=>new(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=address};
    private static async Task Login(HttpClient client,string name,string password)
    {
        client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
        using var response=await client.PostAsJsonAsync("/api/auth/login",new RacLoginRequest(name,password));
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
    }
    private static async Task<JsonElement> Read(HttpClient client,string path)
    {
        using var response=await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var document=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(document.RootElement.GetProperty("tradingAuthorized").GetBoolean());
        return document.RootElement.Clone();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Actual_rac_session_and_csrf_enforce_custody_resolution(bool enabled)
    {
        if(!OperatingSystem.IsWindows())return;
        var connection=@"Server=(localdb)\MSSQLLocalDB;Database=RAC_CUSTODY_HTTP_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True";
        var builder=WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(connection));
        builder.Services.AddRacAuthentication(true);
        var stream=Guid.NewGuid();
        if(enabled)
        {
            foreach(var flag in new[]{"StatusEnabled","MonitorEnabled","HistoryEnabled","AlertsEnabled","ReceiptsEnabled","AdvisoryEnabled","IncidentsEnabled","ResolutionsEnabled"})
                builder.Configuration["ResearchCustody:"+flag]="true";
            builder.Configuration["Specialists:AnaAdvisory:Enabled"]="true";
            builder.Configuration["ResearchCustody:AlertStreamId"]=stream.ToString();
        }
        builder.Services.AddRacResearchCustodyIncidents(builder.Configuration);
        await using var app=builder.Build();
        app.UseRacSecurity();
        app.MapRacAuthentication();
        app.MapRacResearchCustodyIncidents();
        var factory=app.Services.GetRequiredService<IDbContextFactory<RacDbContext>>();
        var password=Guid.NewGuid().ToString("N");
        var reviewer=new RacUser{UserName="reviewer",NormalizedUserName="REVIEWER",PasswordHash="",Role=RacRoles.RiskReviewer};
        var viewer=new RacUser{UserName="viewer",NormalizedUserName="VIEWER",PasswordHash="",Role=RacRoles.Viewer};
        var hasher=app.Services.GetRequiredService<IPasswordHasher<RacUser>>();
        reviewer.PasswordHash=hasher.HashPassword(reviewer,password);
        viewer.PasswordHash=hasher.HashPassword(viewer,password);
        try
        {
            await using(var db=await factory.CreateDbContextAsync())
            {
                await db.Database.EnsureCreatedAsync();
                db.Users.AddRange(reviewer,viewer);
                await db.SaveChangesAsync();
            }
            var now=DateTimeOffset.UtcNow;
            var failure=new RacResearchCustodyNotice(stream,1,now.AddHours(-2),"UNAVAILABLE");
            var recovery=new RacResearchCustodyNotice(stream,2,now.AddHours(-1),"CONSISTENT");
            if(enabled)
            {
                var messages=new RacAgentMessageStore(factory);
                var receipts=new RacResearchCustodyReceiptStore(factory);
                foreach(var notice in new[]{failure,recovery})
                    foreach(var recipient in new[]{"ana","carlos"})
                    {
                        var message=notice.BuildMessage(recipient);
                        await messages.SaveAsync(message,default);
                        await receipts.ConfirmAsync(message.Id,recipient,now.AddMinutes(-1),default);
                    }
            }
            await app.StartAsync();
            var address=new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            using var anonymous=Client(address);
            using var viewerClient=Client(address);
            using var reviewerClient=Client(address);
            var path=Path+"/"+failure.BuildMessage("ana").CorrelationId+"/resolution";
            var bogus=new RacCustodyResolutionRequest(new string('A',64),Reason);
            anonymous.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
            Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync(Path)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.PostAsJsonAsync(path,bogus)).StatusCode);
            await Login(viewerClient,viewer.UserName,password);
            Assert.Equal(HttpStatusCode.Forbidden,(await viewerClient.GetAsync(Path)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,(await viewerClient.PostAsJsonAsync(path,bogus)).StatusCode);
            await Login(reviewerClient,reviewer.UserName,password);
            Assert.Equal(HttpStatusCode.BadRequest,(await reviewerClient.GetAsync(Path+"?limit=101")).StatusCode);
            reviewerClient.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
            Assert.Equal(HttpStatusCode.Forbidden,(await reviewerClient.PostAsJsonAsync(path,bogus)).StatusCode);
            reviewerClient.DefaultRequestHeaders.TryAddWithoutValidation(RacAuthentication.CsrfHeader,new[]{"1","1"});
            Assert.Equal(HttpStatusCode.Forbidden,(await reviewerClient.PostAsJsonAsync(path,bogus)).StatusCode);
            reviewerClient.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
            reviewerClient.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
            if(!enabled)
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable,(await reviewerClient.GetAsync(Path)).StatusCode);
                Assert.Equal(HttpStatusCode.ServiceUnavailable,(await reviewerClient.PostAsJsonAsync(path,bogus)).StatusCode);
                await using var db=await factory.CreateDbContextAsync();
                Assert.Empty(await db.AgentMessages.ToListAsync());
                return;
            }
            var inventory=await Read(reviewerClient,Path+"?limit=1");
            var incident=Assert.Single(inventory.GetProperty("incidents").EnumerateArray());
            var digest=incident.GetProperty("resolutionDigest").GetString()!;
            Assert.Equal("MATCHED",inventory.GetProperty("integrity").GetString());
            Assert.Equal(1,inventory.GetProperty("openCount").GetInt32());
            Assert.Equal(0,inventory.GetProperty("resolvedCount").GetInt32());
            Assert.False(inventory.GetProperty("resolutionsTruncated").GetBoolean());
            Assert.Equal(HttpStatusCode.Conflict,(await reviewerClient.PostAsJsonAsync(path,bogus)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,(await reviewerClient.PostAsJsonAsync(path,new RacCustodyResolutionRequest(digest,"short"))).StatusCode);
            var request=new RacCustodyResolutionRequest(digest,Reason);
            using var result=await reviewerClient.PostAsJsonAsync(path,request);
            Assert.Equal(HttpStatusCode.OK,result.StatusCode);
            Assert.True(result.Headers.CacheControl?.NoStore);
            var decision=await result.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(reviewer.Id,decision.GetProperty("reviewerId").GetGuid());
            Assert.False(decision.GetProperty("independentValidation").GetBoolean());
            Assert.False(decision.GetProperty("tradingAuthorized").GetBoolean());
            using var replay=await reviewerClient.PostAsJsonAsync(path,request);
            Assert.Equal(HttpStatusCode.OK,replay.StatusCode);
            var replayDecision=await replay.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(decision.GetProperty("recordedUtc").GetString(),replayDecision.GetProperty("recordedUtc").GetString());
            Assert.Equal(HttpStatusCode.Conflict,(await reviewerClient.PostAsJsonAsync(path,request with {Justification="Another valid justification."})).StatusCode);
            inventory=await Read(reviewerClient,Path);
            Assert.Equal(0,inventory.GetProperty("openCount").GetInt32());
            Assert.Equal(1,inventory.GetProperty("resolvedCount").GetInt32());
            await using(var db=await factory.CreateDbContextAsync())
            {
                Assert.Equal(9,await db.AgentMessages.CountAsync());
                Assert.Empty(await db.AgentTasks.ToListAsync());
                Assert.False(await db.TestnetOrders.AnyAsync());
                var row=await db.AgentMessages.SingleAsync(x=>x.Kind=="CustodyResolution");
                row.Content=row.Content.Replace(Reason,"Tampered custody resolution.");
                await db.SaveChangesAsync();
            }
            inventory=await Read(reviewerClient,Path);
            Assert.Equal("INCOMPLETE",inventory.GetProperty("integrity").GetString());
            Assert.Equal(1,inventory.GetProperty("openCount").GetInt32());
            Assert.Equal(0,inventory.GetProperty("resolvedCount").GetInt32());
            Assert.Equal(HttpStatusCode.Conflict,(await reviewerClient.PostAsJsonAsync(path,request)).StatusCode);
            await using(var db=await factory.CreateDbContextAsync())
            {
                var user=await db.Users.SingleAsync(x=>x.Id==reviewer.Id);
                user.Enabled=false;
                await db.SaveChangesAsync();
            }
            Assert.Equal(HttpStatusCode.Unauthorized,(await reviewerClient.GetAsync(Path)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized,(await reviewerClient.PostAsJsonAsync(path,request)).StatusCode);
        }
        finally
        {
            await app.StopAsync();
            await using var db=await factory.CreateDbContextAsync();
            await db.Database.EnsureDeletedAsync();
        }
    }
}
