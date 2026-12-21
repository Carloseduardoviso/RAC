using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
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

public sealed class ResearchAbstentionCustodySnapshotExportTests
{
    private const string Path="/api/ana/research/custody-snapshot";
    private static void Configure(IConfiguration config,Guid stream,bool enabled)
    {
        foreach(var flag in new[]{"StatusEnabled","MonitorEnabled","HistoryEnabled","AlertsEnabled","ReceiptsEnabled","AdvisoryEnabled","IncidentsEnabled","ResolutionsEnabled"})
            config["ResearchCustody:"+flag]="true";
        config["ResearchCustody:SnapshotExportEnabled"]=enabled.ToString();
        config["ResearchCustody:AlertStreamId"]=stream.ToString();
        config["Specialists:AnaAdvisory:Enabled"]="true";
    }

    [Fact]
    public void Export_requires_explicit_opt_in_and_complete_resolution_chain()
    {
        var cfg=new ConfigurationBuilder().AddInMemoryCollection().Build();
        var off=new ServiceCollection();
        off.AddRacResearchCustodyIncidents(cfg);
        Assert.DoesNotContain(off,x=>x.ServiceType==typeof(RacResearchCustodySnapshotExport));
        cfg["ResearchCustody:SnapshotExportEnabled"]="true";
        Assert.Throws<InvalidOperationException>(()=>new ServiceCollection().AddRacResearchCustodyIncidents(cfg));
        Configure(cfg,Guid.NewGuid(),true);
        cfg["ResearchCustody:ReceiptsEnabled"]="false";
        Assert.Throws<InvalidOperationException>(()=>new ServiceCollection().AddRacResearchCustodyIncidents(cfg));
        cfg["ResearchCustody:ReceiptsEnabled"]="true";
        var on=new ServiceCollection();
        on.AddRacResearchCustodyIncidents(cfg);
        Assert.Contains(on,x=>x.ServiceType==typeof(RacResearchCustodySnapshotExport));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Native_session_export_is_canonical_read_only_and_fails_closed(bool enabled)
    {
        if(!OperatingSystem.IsWindows())return;
        var connection=@"Server=(localdb)\MSSQLLocalDB;Database=RAC_CUSTODY_EXPORT_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True";
        var builder=WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(connection));
        builder.Services.AddRacAuthentication(true);
        var stream=Guid.NewGuid();
        Configure(builder.Configuration,stream,enabled);
        builder.Services.AddRacResearchCustodyIncidents(builder.Configuration);
        await using var app=builder.Build();
        app.UseRacSecurity();
        app.MapRacAuthentication();
        app.MapRacResearchCustodyIncidents();
        var factory=app.Services.GetRequiredService<IDbContextFactory<RacDbContext>>();
        var password=Guid.NewGuid().ToString("N");
        var reviewer=new RacUser{UserName="reviewer",NormalizedUserName="REVIEWER",Role=RacRoles.RiskReviewer,PasswordHash=""};
        var viewer=new RacUser{UserName="viewer",NormalizedUserName="VIEWER",Role=RacRoles.Viewer,PasswordHash=""};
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
            await app.StartAsync();
            var address=new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            HttpClient Client()=>new(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=address};
            async Task Login(HttpClient client,RacUser user)
            {
                client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
                Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync("/api/auth/login",new RacLoginRequest(user.UserName,password))).StatusCode);
            }
            using var anonymous=Client();
            using var viewerClient=Client();
            using var reviewerClient=Client();
            Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync(Path)).StatusCode);
            await Login(viewerClient,viewer);
            Assert.Equal(HttpStatusCode.Forbidden,(await viewerClient.GetAsync(Path)).StatusCode);
            await Login(reviewerClient,reviewer);
            if(!enabled)
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable,(await reviewerClient.GetAsync(Path)).StatusCode);
                return;
            }
            Assert.Equal(HttpStatusCode.Conflict,(await reviewerClient.GetAsync(Path)).StatusCode);
            var now=DateTimeOffset.UtcNow;
            var messages=new RacAgentMessageStore(factory);
            var receipts=new RacResearchCustodyReceiptStore(factory);
            var notice=new RacResearchCustodyNotice(stream,1,now.AddMinutes(-2),"CONSISTENT");
            foreach(var recipient in new[]{"ana","carlos"})
            {
                var message=notice.BuildMessage(recipient);
                await messages.SaveAsync(message,default);
                await receipts.ConfirmAsync(message.Id,recipient,now.AddMinutes(-1),default);
            }
            using var response=await reviewerClient.GetAsync(Path);
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal("application/json",response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("attachment",response.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Equal("false",response.Headers.GetValues("X-RAC-Trading-Authorized").Single());
            var raw=await response.Content.ReadAsByteArrayAsync();
            var snapshot=JsonSerializer.Deserialize<ResearchCustodySnapshotAttestation.Snapshot>(raw)!;
            Assert.Equal(raw,JsonSerializer.SerializeToUtf8Bytes(snapshot));
            Assert.Equal(stream,snapshot.StreamId);
            Assert.Equal("MATCHED",snapshot.Integrity);
            Assert.Equal(2,snapshot.Notices);
            Assert.Equal(2,snapshot.Receipts);
            Assert.Equal(0,snapshot.Resolutions);
            Assert.Equal(ResearchCustodySnapshotAttestation.CheckpointSha256(snapshot),response.Headers.GetValues("X-RAC-Checkpoint-SHA256").Single());
            var directory=Directory.CreateTempSubdirectory("rac-export-test-");
            try
            {
                var file=System.IO.Path.Combine(directory.FullName,"snapshot.json");
                await File.WriteAllBytesAsync(file,raw);
                using var output=new StringWriter();
                using var error=new StringWriter();
                Assert.Equal(0,await ResearchCustodyTrustCli.RunAsync(["--custody-snapshot-payload",file],output,error,DateTimeOffset.UtcNow));
                using var payload=JsonDocument.Parse(output.ToString());
                Assert.Equal(ResearchCustodySnapshotAttestation.CheckpointSha256(snapshot),payload.RootElement.GetProperty("Sha256").GetString());
            }
            finally{directory.Delete(true);}
            await using(var db=await factory.CreateDbContextAsync())
            {
                Assert.Equal(4,await db.AgentMessages.CountAsync());
                Assert.Empty(await db.AgentTasks.ToListAsync());
                Assert.False(await db.TestnetOrders.AnyAsync());
                var row=await db.AgentMessages.FirstAsync(x=>x.Kind=="CustodyNotice");
                row.Content="{}";
                await db.SaveChangesAsync();
            }
            Assert.Equal(HttpStatusCode.Conflict,(await reviewerClient.GetAsync(Path)).StatusCode);
            await using(var db=await factory.CreateDbContextAsync())
            {
                var user=await db.Users.SingleAsync(x=>x.Id==reviewer.Id);
                user.Enabled=false;
                await db.SaveChangesAsync();
            }
            Assert.Equal(HttpStatusCode.Unauthorized,(await reviewerClient.GetAsync(Path)).StatusCode);
        }
        finally
        {
            await app.StopAsync();
            await using var db=await factory.CreateDbContextAsync();
            await db.Database.EnsureDeletedAsync();
        }
    }
}
