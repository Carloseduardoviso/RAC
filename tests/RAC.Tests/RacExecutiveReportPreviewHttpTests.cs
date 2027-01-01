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
        var connection=new SqlConnectionStringBuilder
        {
            DataSource=@"(localdb)\MSSQLLocalDB",
            InitialCatalog="RAC_EXECUTIVE_HTTP_TEST_"+Guid.NewGuid().ToString("N"),
            IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
        }.ConnectionString;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(connection).Options;
        var builder=WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(connection));
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRacAuthentication(true);
        var app=builder.Build();
        app.UseRacSecurity();
        app.MapRacAuthentication();
        app.MapRacExecutiveReportPreviewEndpoint();

        var password=Guid.NewGuid().ToString("N")+"Aa!"; // Generated only for the disposable fixture.
        const string ownerName="synthetic-executive-owner";
        try
        {
            await using (var db=new RacDbContext(options))
            {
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
            using var client=new HttpClient(new HttpClientHandler
                {UseCookies=true,AllowAutoRedirect=false,UseProxy=false})
                {BaseAddress=new Uri(app.Urls.Single())};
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
            var energy=Assert.Single(metrics.Where(x=>x.GetProperty("name").GetString()=="demo-estimated-energy-cost"));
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
        }
        finally
        {
            try{await app.StopAsync();}
            finally
            {
                await app.DisposeAsync();
                await using var db=new RacDbContext(options);
                await db.Database.EnsureDeletedAsync();
            }
        }
    }

    private static void AssertPassive(JsonElement preview)
    {
        foreach(var field in new[]{"preferencesPersisted","scheduleCreated","notificationsAuthorized","reportDelivered","tradingAuthorized"})
            Assert.False(preview.GetProperty(field).GetBoolean());
    }
}
