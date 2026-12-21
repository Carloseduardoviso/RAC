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
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Tests;

public sealed class ResearchAbstentionCustodyEndToEndTests
{
    private const string ExportPath="/api/ana/research/custody-snapshot";
    private const string IncidentPath="/api/ana/research/custody-incidents";
    private static string Pin(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));

    private static async Task<(int ExitCode,string Output,string Error)> CliAsync(string directory,params string[] args)
    {
        var info=new ProcessStartInfo("dotnet"){UseShellExecute=false,RedirectStandardOutput=true,
            RedirectStandardError=true,CreateNoWindow=true,WorkingDirectory=directory};
        info.ArgumentList.Add(typeof(ResearchCustodyTrustCli).Assembly.Location);
        foreach(var arg in args)info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new InvalidOperationException("CLI did not start.");
        var output=process.StandardOutput.ReadToEndAsync();
        var error=process.StandardError.ReadToEndAsync();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try{await process.WaitForExitAsync(timeout.Token);}
        catch(OperationCanceledException)
        {
            if(!process.HasExited)process.Kill(entireProcessTree:true);
            await process.WaitForExitAsync();
            throw;
        }
        return (process.ExitCode,await output,await error);
    }

    private static async Task<(byte[] Payload,string Sha256)> PayloadAsync(string directory,string command,string filename)
    {
        var cli=await CliAsync(directory,command,filename);
        Assert.True(cli.ExitCode==0,cli.Error);
        using var json=JsonDocument.Parse(cli.Output);
        Assert.False(json.RootElement.GetProperty("TradingAuthorized").GetBoolean());
        var payload=Convert.FromBase64String(json.RootElement.GetProperty("PayloadBase64").GetString()!);
        var sha=json.RootElement.GetProperty("Sha256").GetString()!;
        Assert.Equal(Pin(payload),sha);
        return (payload,sha);
    }

    private static async Task<ResearchCustodySnapshotAttestation.Snapshot> ExportAsync(HttpClient client,string path)
    {
        using var response=await client.GetAsync(ExportPath);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        var bytes=await response.Content.ReadAsByteArrayAsync();
        var snapshot=JsonSerializer.Deserialize<ResearchCustodySnapshotAttestation.Snapshot>(bytes)!;
        Assert.Equal("false",response.Headers.GetValues("X-RAC-Trading-Authorized").Single());
        Assert.Equal(ResearchCustodySnapshotAttestation.CheckpointSha256(snapshot),
            response.Headers.GetValues("X-RAC-Checkpoint-SHA256").Single());
        await File.WriteAllBytesAsync(path,bytes);
        return snapshot;
    }

    [Fact]
    public async Task Native_http_resolution_export_external_signing_and_cli_reject_coherent_database_rewrite()
    {
        if(!OperatingSystem.IsWindows())return;
        var connection=@"Server=(localdb)\MSSQLLocalDB;Database=RAC_CUSTODY_E2E_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True";
        var builder=WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(connection));
        builder.Services.AddRacAuthentication(true);
        var stream=Guid.NewGuid();
        foreach(var flag in new[]{"StatusEnabled","MonitorEnabled","HistoryEnabled","AlertsEnabled","ReceiptsEnabled",
            "AdvisoryEnabled","IncidentsEnabled","ResolutionsEnabled","SnapshotExportEnabled"})
            builder.Configuration["ResearchCustody:"+flag]="true";
        builder.Configuration["ResearchCustody:AlertStreamId"]=stream.ToString();
        builder.Configuration["Specialists:AnaAdvisory:Enabled"]="true";
        builder.Services.AddRacResearchCustodyIncidents(builder.Configuration);
        await using var app=builder.Build();
        app.UseRacSecurity();
        app.MapRacAuthentication();
        app.MapRacResearchCustodyIncidents();
        var factory=app.Services.GetRequiredService<IDbContextFactory<RacDbContext>>();
        var reviewer=new RacUser{UserName="reviewer",NormalizedUserName="REVIEWER",PasswordHash="",Role=RacRoles.RiskReviewer};
        var password=Guid.NewGuid().ToString("N");
        reviewer.PasswordHash=app.Services.GetRequiredService<IPasswordHasher<RacUser>>().HashPassword(reviewer,password);
        var directory=Directory.CreateTempSubdirectory("rac-custody-e2e-");
        string P(string name)=>Path.Combine(directory.FullName,name);
        try
        {
            await using(var db=await factory.CreateDbContextAsync())
            {
                await db.Database.EnsureCreatedAsync();
                db.Users.Add(reviewer);
                await db.SaveChangesAsync();
            }
            var now=DateTimeOffset.UtcNow;
            var source=new RacResearchCustodyNotice(stream,1,now.AddHours(-2),"UNAVAILABLE");
            var recovery=new RacResearchCustodyNotice(stream,2,now.AddHours(-1),"CONSISTENT");
            var messages=new RacAgentMessageStore(factory);
            var receipts=new RacResearchCustodyReceiptStore(factory);
            foreach(var notice in new[]{source,recovery})
                foreach(var recipient in new[]{"ana","carlos"})
                {
                    var message=notice.BuildMessage(recipient);
                    await messages.SaveAsync(message,default);
                    await receipts.ConfirmAsync(message.Id,recipient,now.AddMinutes(-1),default);
                }
            await app.StartAsync();
            var address=new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=address};
            client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
            using(var login=await client.PostAsJsonAsync("/api/auth/login",new RacLoginRequest(reviewer.UserName,password)))
                Assert.Equal(HttpStatusCode.OK,login.StatusCode);
            var inventory=await client.GetFromJsonAsync<JsonElement>(IncidentPath);
            var incident=Assert.Single(inventory.GetProperty("incidents").EnumerateArray());
            using(var decision=await client.PostAsJsonAsync(IncidentPath+"/"+incident.GetProperty("correlationId").GetGuid()+"/resolution",
                new RacCustodyResolutionRequest(incident.GetProperty("resolutionDigest").GetString()!,"E2E isolated recovery reviewed.")))
            {
                Assert.Equal(HttpStatusCode.OK,decision.StatusCode);
                var result=await decision.Content.ReadFromJsonAsync<JsonElement>();
                Assert.Equal(reviewer.Id,result.GetProperty("reviewerId").GetGuid());
                Assert.False(result.GetProperty("tradingAuthorized").GetBoolean());
            }

            var signed=await ExportAsync(client,P("signed.json"));
            Assert.Equal("MATCHED",signed.Integrity);
            Assert.Equal(1,signed.ResolvedIncidents);
            var signingPayload=await PayloadAsync(directory.FullName,"--custody-snapshot-payload","signed.json");
            // Keys live only in this test harness, outside API DI and the offline CLI process.
            using var signer=RSA.Create(2048);
            using var root=RSA.Create(2048);
            var signerSpki=signer.ExportSubjectPublicKeyInfo();
            var rootSpki=root.ExportSubjectPublicKeyInfo();
            await File.WriteAllBytesAsync(P("snapshot.sig"),signer.SignData(signingPayload.Payload,HashAlgorithmName.SHA256,RSASignaturePadding.Pss));
            await File.WriteAllBytesAsync(P("root.der"),rootSpki);
            var manifest=new ResearchCustodyTrustManifest.Manifest(stream,1,DateTimeOffset.UtcNow,
                signed.CapturedUtc.AddMinutes(-1),signed.CapturedUtc.AddHours(1),"ACTIVE",
                Convert.ToBase64String(signerSpki),Pin(signerSpki),signingPayload.Sha256);
            await File.WriteAllBytesAsync(P("manifest.json"),JsonSerializer.SerializeToUtf8Bytes(manifest));
            var trustPayload=await PayloadAsync(directory.FullName,"--custody-trust-payload","manifest.json");
            await File.WriteAllBytesAsync(P("root.sig"),root.SignData(trustPayload.Payload,HashAlgorithmName.SHA256,RSASignaturePadding.Pss));
            var current=await ExportAsync(client,P("current.json"));
            Assert.Equal(signed.RowsSha256,current.RowsSha256);
            string[] args=["--verify-custody-trust","manifest.json","root.der","root.sig","signed.json","current.json",
                "snapshot.sig",stream.ToString("D"),"1",Pin(rootSpki),trustPayload.Sha256,"60"];
            var verified=await CliAsync(directory.FullName,args);
            Assert.True(verified.ExitCode==0,verified.Error+" "+verified.Output);
            using(var result=JsonDocument.Parse(verified.Output))
            {
                Assert.True(result.RootElement.GetProperty("ManifestVerified").GetBoolean());
                Assert.True(result.RootElement.GetProperty("SignatureVerified").GetBoolean());
                Assert.True(result.RootElement.GetProperty("SnapshotMatched").GetBoolean());
                Assert.False(result.RootElement.GetProperty("IndependentAcceptance").GetBoolean());
                Assert.False(result.RootElement.GetProperty("TradingAuthorized").GetBoolean());
            }
            await using(var db=await factory.CreateDbContextAsync())
            {
                Assert.Equal(9,await db.AgentMessages.CountAsync());
                Assert.Empty(await db.AgentTasks.ToListAsync());
                Assert.False(await db.TestnetOrders.AnyAsync());
                var tail=recovery.BuildMessage("ana").CorrelationId;
                db.AgentMessages.RemoveRange(await db.AgentMessages.Where(x=>x.CorrelationId==tail || x.Kind=="CustodyResolution").ToListAsync());
                await db.SaveChangesAsync();
            }
            // The remaining SQL chain is structurally matched, but differs from the external checkpoint.
            current=await ExportAsync(client,P("current.json"));
            Assert.Equal("MATCHED",current.Integrity);
            Assert.Equal(1,current.ValidTransitions);
            Assert.Equal(0,current.ResolvedIncidents);
            var rejected=await CliAsync(directory.FullName,args);
            Assert.Equal(3,rejected.ExitCode);
            using(var result=JsonDocument.Parse(rejected.Output))
            {
                Assert.True(result.RootElement.GetProperty("ManifestVerified").GetBoolean());
                Assert.True(result.RootElement.GetProperty("SignatureVerified").GetBoolean());
                Assert.False(result.RootElement.GetProperty("SnapshotMatched").GetBoolean());
                Assert.Equal("CUSTODY_SNAPSHOT_CHANGED",result.RootElement.GetProperty("Reason").GetString());
                Assert.False(result.RootElement.GetProperty("TradingAuthorized").GetBoolean());
            }
            Assert.Equal(6,directory.GetFiles().Length);
        }
        finally
        {
            await app.StopAsync();
            await using var db=await factory.CreateDbContextAsync();
            await db.Database.EnsureDeletedAsync();
            directory.Delete(true);
        }
    }
}
