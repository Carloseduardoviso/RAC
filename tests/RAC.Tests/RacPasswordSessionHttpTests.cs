using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacPasswordSessionHttpTests
{
    [Fact]
    public async Task Password_change_rejects_old_cookie_and_new_login_succeeds()
    {
        if (!OperatingSystem.IsWindows()) return;

        var options = new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_SESSION_TEST_" +
                Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True")
            .Options;
        const string original = "synthetic-original-123!";
        const string replacement = "synthetic-replacement-456!";
        var hasher = new PasswordHasher<RacUser>();
        try
        {
            await using (var setup = new RacDbContext(options))
            {
                await setup.Database.MigrateAsync();
                var user = new RacUser
                {
                    UserName = "test", NormalizedUserName = "TEST",
                    Role = RacRoles.Viewer, PasswordHash = ""
                };
                // Force a legitimate legacy work factor so the first login also rehashes.
                var legacyHasher = new PasswordHasher<RacUser>(
                    Options.Create(new PasswordHasherOptions { IterationCount = 1000 }));
                user.PasswordHash = legacyHasher.HashPassword(user, original);
                setup.Users.Add(user);
                await setup.SaveChangesAsync();
            }

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton<IDbContextFactory<RacDbContext>>(new TestFactory(options));
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddRacAuthentication(true);
            await using var app = builder.Build();
            app.UseRacSecurity();
            app.MapRacAuthentication();
            await app.StartAsync();
            try
            {
                var address = new Uri(app.Urls.Single());
                using var oldClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                    { BaseAddress = address };
                using var newClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                    { BaseAddress = address };

                async Task<HttpStatusCode> Login(HttpClient client, string password)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
                    { Content = JsonContent.Create(new RacLoginRequest("test", password)) };
                    request.Headers.Add(RacAuthentication.CsrfHeader, "1");
                    using var response = await client.SendAsync(request);
                    return response.StatusCode;
                }

                async Task<HttpStatusCode> Me(HttpClient client)
                {
                    using var response = await client.GetAsync("/api/auth/me");
                    return response.StatusCode;
                }

                Assert.Equal(HttpStatusCode.OK, await Login(oldClient, original));
                Assert.Equal(HttpStatusCode.OK, await Me(oldClient));

                await using (var change = new RacDbContext(options))
                {
                    var user = await change.Users.SingleAsync();
                    user.PasswordHash = hasher.HashPassword(user, replacement);
                    await change.SaveChangesAsync();
                }

                Assert.Equal(HttpStatusCode.Unauthorized, await Me(oldClient));
                Assert.Equal(HttpStatusCode.Unauthorized, await Login(newClient, original));
                Assert.Equal(HttpStatusCode.OK, await Login(newClient, replacement));
                Assert.Equal(HttpStatusCode.OK, await Me(newClient));
                Assert.Equal(HttpStatusCode.Unauthorized, await Me(oldClient));
            }
            finally { await app.StopAsync(); }
        }
        finally
        {
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private sealed class TestFactory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }
}