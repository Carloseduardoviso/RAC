using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Api.Services;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

/// <summary>Exercises the actual read-only endpoint and normal session policy in an isolated host.</summary>
public sealed class RacExecutiveReportPreviewHttpTests
{
    private const string Path="/api/admin/executive-report-preview";
    private const string Selection="?cadence=Monthly&periods=1&categories=Costs&format=";
    private const string Incomplete="?cadence=Monthly&periods=3&categories=Costs&format=";
    private const string SessionMigration="20261222132256_RacUserSessions";

    [Fact]
    public async Task Owner_preview_matches_returned_fictional_zip_and_incomplete_selection_has_no_package()
    {
        if(!OperatingSystem.IsWindows())return;
        // A uniquely named disposable database and ephemeral data-protection keys: no operational host/configuration.
        var fixtureDatabase="RAC_EXECUTIVE_HTTP_TEST_"+Guid.NewGuid().ToString("N");
        var connection=new SqlConnectionStringBuilder
        {
            DataSource=@"(localdb)\MSSQLLocalDB",
            InitialCatalog=fixtureDatabase,
            IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
        }.ConnectionString;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(connection).Options;
        using var apiIsolation=new WebFixtureDirectory();
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions
            {EnvironmentName="Production",ContentRootPath=apiIsolation.Root,Args=Array.Empty<string>()});
        // Do not use ambient appsettings/host endpoints. The only API binding is explicit loopback.
        builder.Configuration.Sources.Clear();
        builder.WebHost.ConfigureKestrel(kestrel=>kestrel.Listen(IPAddress.Loopback,0));
        Assert.Empty(builder.Configuration.Sources);
        builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(connection));
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRacAuthentication(true);
        var app=builder.Build();
        app.UseRacSecurity();
        app.MapRacAuthentication();
        app.MapRacExecutiveReportPreviewEndpoint();
        app.MapRacExecutiveReportDemoEndpoint();

        var password=Guid.NewGuid().ToString("N")+"Aa!"; // Generated only for the disposable fixture.
        const string ownerName="synthetic-executive-owner";
        try
        {
            await using (var db=new RacDbContext(options))
            {
                Assert.Equal(fixtureDatabase,db.Database.GetDbConnection().Database);
                Assert.Equal(@"(localdb)\MSSQLLocalDB",db.Database.GetDbConnection().DataSource);
                await db.GetService<IMigrator>().MigrateAsync(SessionMigration);
                var owner=new RacUser
                {
                    Id=Guid.NewGuid(),UserName=ownerName,NormalizedUserName=ownerName.ToUpperInvariant(),
                    Role=RacRoles.Administrator,PasswordHash=""
                };
                owner.PasswordHash=new PasswordHasher<RacUser>().HashPassword(owner,password);
                db.Users.Add(owner);
                await db.SaveChangesAsync();
            }
            await app.StartAsync();
            var apiOrigin=new Uri(Assert.Single(app.Urls));
            Assert.Equal("http",apiOrigin.Scheme);
            Assert.Equal("127.0.0.1",apiOrigin.Host);
            Assert.True(apiOrigin.Port>0);
            using var client=new HttpClient(new HttpClientHandler
                {UseCookies=true,AllowAutoRedirect=false,UseProxy=false})
                {BaseAddress=apiOrigin};
            client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
            using(var login=await client.PostAsJsonAsync("/api/auth/login",new{UserName=ownerName,Password=password}))
                Assert.Equal(HttpStatusCode.OK,login.StatusCode);

            using var response=await client.GetAsync(Path+Selection+"preview");
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal("application/json",response.Content.Headers.ContentType?.MediaType);
            using var document=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
            var preview=document.RootElement;
            Assert.Equal("Monthly",preview.GetProperty("frequency").GetString());
            Assert.Equal("Costs",Assert.Single(preview.GetProperty("categories").EnumerateArray()).GetString());
            var window=Assert.Single(preview.GetProperty("windows").EnumerateArray());
            Assert.Equal("2028-02-01",window.GetProperty("startInclusive").GetString());
            Assert.Equal("2028-03-01",window.GetProperty("endExclusive").GetString());
            Assert.Empty(preview.GetProperty("missingPeriods").EnumerateArray());
            var metrics=preview.GetProperty("metrics").EnumerateArray().ToArray();
            Assert.Equal(6,metrics.Length);
            Assert.All(metrics,m=>Assert.Equal("Costs",m.GetProperty("category").GetString()));
            var energy=Assert.Single(metrics,x=>x.GetProperty("name").GetString()=="demo-estimated-energy-cost");
            Assert.Equal("1.81",energy.GetProperty("value").GetString());
            Assert.Equal("BRL",energy.GetProperty("unit").GetString());
            Assert.True(preview.GetProperty("packageAvailable").GetBoolean());
            Assert.True(preview.GetProperty("packageVerifiedAtBuild").GetBoolean());
            Assert.Equal("DECLARED_PACKAGE_ONLY",preview.GetProperty("status").GetString());
            AssertPassive(preview);

            using var download=await client.GetAsync(Path+Selection+"zip");
            Assert.Equal(HttpStatusCode.OK,download.StatusCode);
            Assert.True(download.Headers.CacheControl?.NoStore);
            Assert.Equal("application/zip",download.Content.Headers.ContentType?.MediaType);
            Assert.Equal("rac-executive-preview.zip",download.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
            var bytes=await download.Content.ReadAsByteArrayAsync();
            Assert.Equal(preview.GetProperty("packageSha256").GetString(),Convert.ToHexString(SHA256.HashData(bytes)));
            using(var archive=new ZipArchive(new MemoryStream(bytes,writable:false),ZipArchiveMode.Read))
            {
                Assert.Equal(new[]{"executive-series-demo.csv","executive-series-demo.html","executive-series-demo.pdf",
                    "executive-series-demo.xlsx","manifest.json"},archive.Entries.Select(x=>x.FullName).Order(StringComparer.Ordinal).ToArray());
                using var manifest=JsonDocument.Parse(archive.GetEntry("manifest.json")!.Open());
                Assert.Equal("SYNTHETIC_ONLY",manifest.RootElement.GetProperty("scope").GetString());
                Assert.Equal("PAPER_DEMO",manifest.RootElement.GetProperty("environment").GetString());
            }

            using var missing=await client.GetAsync(Path+Incomplete+"preview");
            Assert.Equal(HttpStatusCode.OK,missing.StatusCode);
            Assert.True(missing.Headers.CacheControl?.NoStore);
            using var unavailableDocument=JsonDocument.Parse(await missing.Content.ReadAsByteArrayAsync());
            var unavailable=unavailableDocument.RootElement;
            Assert.Equal(3,unavailable.GetProperty("windows").GetArrayLength());
            Assert.Single(unavailable.GetProperty("missingPeriods").EnumerateArray());
            Assert.Empty(unavailable.GetProperty("metrics").EnumerateArray());
            Assert.False(unavailable.GetProperty("packageAvailable").GetBoolean());
            Assert.False(unavailable.GetProperty("packageVerifiedAtBuild").GetBoolean());
            Assert.Equal(JsonValueKind.Null,unavailable.GetProperty("packageSha256").ValueKind);
            AssertPassive(unavailable);
            using var absentZip=await client.GetAsync(Path+Incomplete+"zip");
            Assert.Equal(HttpStatusCode.UnprocessableEntity,absentZip.StatusCode);
            Assert.True(absentZip.Headers.CacheControl?.NoStore);
            Assert.Empty(await absentZip.Content.ReadAsByteArrayAsync());

            using var fixedDemo=await client.GetAsync("/api/admin/executive-report-demo");
            Assert.Equal(HttpStatusCode.OK,fixedDemo.StatusCode);
            Assert.Equal("rac-executive-demo.zip",fixedDemo.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
            var fixedBytes=await fixedDemo.Content.ReadAsByteArrayAsync();
            await AssertThroughWebProxy(app,ownerName,password,bytes,fixedBytes);
        }
        finally
        {
            try{await app.StopAsync();}
            finally
            {
                await app.DisposeAsync();
                await using var db=new RacDbContext(options);
                await db.Database.EnsureDeletedAsync();
                Assert.False(await db.Database.CanConnectAsync());
            }
        }
    }

    // The built Web process has only the explicitly selected loopback API fixture as its backend.
    private static async Task AssertThroughWebProxy(WebApplication api,string ownerName,string password,
        byte[] expectedZip,byte[] expectedFixedZip)
    {
        var upstream=new Uri(api.Urls.Single());
        Assert.Equal("127.0.0.1",upstream.Host);
        var webRoot=System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory,
            "..","..","..","..","..","src","RAC.Web"));
        var configuration=new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var dll=System.IO.Path.Combine(webRoot,"bin",configuration,"net10.0","RAC.Web.dll");
        Assert.True(File.Exists(dll),"Expected RAC.Web build output.");
        // Use only the built artifact, not its checkout configuration. No inherited host, Kestrel,
        // proxy, connection-string or credential environment is provided to the child.
        using var isolation=new WebFixtureDirectory();
        var dotnet=System.IO.Path.GetFullPath(System.IO.Path.Combine(
            System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(),"..","..","..","dotnet.exe"));
        Assert.True(File.Exists(dotnet),"Expected the installed .NET host.");
        var start=new ProcessStartInfo(dotnet)
        {
            WorkingDirectory=isolation.Root,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true
        };
        start.Environment.Clear();
        var windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        start.Environment["SystemRoot"]=windows;
        start.Environment["WINDIR"]=windows;
        start.Environment["DOTNET_ROOT"]=System.IO.Path.GetDirectoryName(dotnet)!;
        start.Environment["NO_PROXY"]="127.0.0.1,localhost";
        foreach(var name in new[]{"HOME","USERPROFILE","APPDATA","LOCALAPPDATA","TEMP","TMP"})
            start.Environment[name]=isolation.Root;
        start.Environment["ASPNETCORE_ENVIRONMENT"]="Production";
        start.Environment["DOTNET_ENVIRONMENT"]="Production";
        start.ArgumentList.Add(dll);
        start.ArgumentList.Add("--contentRoot");start.ArgumentList.Add(isolation.Root);
        start.ArgumentList.Add("--Kestrel:Endpoints:Fixture:Url");start.ArgumentList.Add("http://127.0.0.1:0");
        start.ArgumentList.Add("--RacApi:BaseUrl");start.ArgumentList.Add(upstream.AbsoluteUri);
        start.ArgumentList.Add("--Logging:LogLevel:Microsoft.Hosting.Lifetime");start.ArgumentList.Add("Information");
        var addresses=new List<string>();
        var ready=new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var web=new Process{StartInfo=start,EnableRaisingEvents=true};
        web.Exited+=(_,_)=>ready.TrySetException(new InvalidOperationException("Web fixture exited before readiness."));
        web.OutputDataReceived+=(_,e)=>
        {
            const string prefix="Now listening on: ";
            var line=e.Data?.Trim();
            if(line is null)return;
            if(line.StartsWith(prefix,StringComparison.Ordinal))addresses.Add(line[prefix.Length..]);
            // Lifetime reports every bound address before the application-started message.
            if(line.StartsWith("Application started.",StringComparison.Ordinal))
                ready.TrySetResult(addresses.ToArray());
        };
        Assert.True(web.Start(),"Web fixture could not start.");
        try
        {
            web.BeginOutputReadLine();
            web.BeginErrorReadLine();
            var address=Assert.Single(await ready.Task.WaitAsync(TimeSpan.FromSeconds(20)));
            Assert.True(Uri.TryCreate(address,UriKind.Absolute,out var origin)&&
                origin.Scheme=="http"&&origin.Host=="127.0.0.1"&&origin.Port>0,
                "Expected exactly one dynamically bound loopback Web fixture address.");
            using var client=new HttpClient(new HttpClientHandler
                {UseCookies=true,AllowAutoRedirect=false,UseProxy=false})
                {BaseAddress=origin!,Timeout=TimeSpan.FromSeconds(30)};
            client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader,"1");
            using(var login=await client.PostAsJsonAsync("/api/auth/login",new{UserName=ownerName,Password=password}))
                Assert.Equal(HttpStatusCode.OK,login.StatusCode);

            using(var previewResponse=await client.GetAsync(Path+Selection+"preview"))
            {
                Assert.Equal(HttpStatusCode.OK,previewResponse.StatusCode);
                Assert.True(previewResponse.Headers.CacheControl?.NoStore);
                Assert.Null(previewResponse.Content.Headers.ContentDisposition);
                using var preview=JsonDocument.Parse(await previewResponse.Content.ReadAsByteArrayAsync());
                Assert.Equal(Convert.ToHexString(SHA256.HashData(expectedZip)),
                    preview.RootElement.GetProperty("packageSha256").GetString());
                AssertPassive(preview.RootElement);
            }
            foreach(var item in new[]{
                (Target:Path+Selection+"zip",Name:"rac-executive-preview.zip",Bytes:expectedZip),
                (Target:"/api/admin/executive-report-demo",Name:"rac-executive-demo.zip",Bytes:expectedFixedZip)})
            {
                using var response=await client.GetAsync(item.Target);
                Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore);
                Assert.Equal("application/zip",response.Content.Headers.ContentType?.MediaType);
                var disposition=response.Content.Headers.ContentDisposition;
                Assert.NotNull(disposition);
                Assert.Equal("attachment",disposition.DispositionType);
                Assert.Equal(item.Name,disposition.FileName?.Trim('"'));
                Assert.Equal(item.Bytes,await response.Content.ReadAsByteArrayAsync());
            }
            using var absent=await client.GetAsync(Path+Incomplete+"zip");
            Assert.Equal(HttpStatusCode.UnprocessableEntity,absent.StatusCode);
            Assert.True(absent.Headers.CacheControl?.NoStore);
            Assert.Null(absent.Content.Headers.ContentDisposition);
            Assert.Empty(await absent.Content.ReadAsByteArrayAsync());
        }
        finally
        {
            if(!web.HasExited)web.Kill(entireProcessTree:true);
            await web.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private sealed class WebFixtureDirectory : IDisposable
    {
        public string Root { get; }=System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "RAC_EXECUTIVE_WEB_FIXTURE_"+Guid.NewGuid().ToString("N"));

        public WebFixtureDirectory()=>Directory.CreateDirectory(Root);
        public void Dispose()=>Directory.Delete(Root,true);
    }

    private static void AssertPassive(JsonElement preview)
    {
        foreach(var field in new[]{"preferencesPersisted","scheduleCreated","notificationsAuthorized","reportDelivered","tradingAuthorized"})
            Assert.False(preview.GetProperty(field).GetBoolean());
    }
}
