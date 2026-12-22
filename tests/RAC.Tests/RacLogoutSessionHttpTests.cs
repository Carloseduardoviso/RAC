using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacLogoutSessionHttpTests
{
    [Fact]
    public async Task Logout_revokes_only_that_session_even_after_restart()
    {
        if (!OperatingSystem.IsWindows()) return;

        var options = new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_LOGOUT_TEST_" +
                Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True")
            .Options;
        var keys = Directory.CreateTempSubdirectory("rac-logout-keys-");
        const string password = "synthetic-logout-123!";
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
                user.PasswordHash = new PasswordHasher<RacUser>().HashPassword(user, password);
                setup.Users.Add(user);
                await setup.SaveChangesAsync();
            }

            async Task<WebApplication> Start()
            {
                var builder = WebApplication.CreateBuilder();
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Services.AddSingleton<IDbContextFactory<RacDbContext>>(new TestFactory(options));
                builder.Services.AddDataProtection().PersistKeysToFileSystem(keys)
                    .SetApplicationName("RAC synthetic logout test");
                builder.Services.AddRacAuthentication(true);
                var app = builder.Build();
                app.UseRacSecurity();
                app.MapRacAuthentication();
                await app.StartAsync();
                return app;
            }

            async Task<string> Login(HttpClient client, CookieContainer cookies)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
                { Content = JsonContent.Create(new RacLoginRequest("test", password)) };
                request.Headers.Add(RacAuthentication.CsrfHeader, "1");
                using var response = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                return Assert.IsType<Cookie>(cookies.GetCookies(client.BaseAddress!)["RAC.Session"]).Value;
            }

            static async Task<HttpStatusCode> Me(Uri address, string cookie)
            {
                using var client = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
                    { BaseAddress = address };
                using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
                request.Headers.Add("Cookie", "RAC.Session=" + cookie);
                using var response = await client.SendAsync(request);
                return response.StatusCode;
            }

            string revoked, surviving;
            await using (var app = await Start())
            {
                try
                {
                    var address = new Uri(app.Urls.Single());
                    var firstCookies = new CookieContainer();
                    var secondCookies = new CookieContainer();
                    using var first = new HttpClient(new HttpClientHandler { CookieContainer = firstCookies })
                        { BaseAddress = address };
                    using var second = new HttpClient(new HttpClientHandler { CookieContainer = secondCookies })
                        { BaseAddress = address };
                    revoked = await Login(first, firstCookies);
                    surviving = await Login(second, secondCookies);
                    Assert.Equal(HttpStatusCode.OK, await Me(address, revoked));
                    Assert.Equal(HttpStatusCode.OK, await Me(address, surviving));

                    using var logout = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
                    logout.Headers.Add(RacAuthentication.CsrfHeader, "1");
                    using var result = await first.SendAsync(logout);
                    Assert.Equal(HttpStatusCode.OK, result.StatusCode);
                    Assert.Equal(HttpStatusCode.Unauthorized, await Me(address, revoked));
                    Assert.Equal(HttpStatusCode.OK, await Me(address, surviving));
                }
                finally { await app.StopAsync(); }
            }

            await using (var restarted = await Start())
            {
                try
                {
                    var address = new Uri(restarted.Urls.Single());
                    Assert.Equal(HttpStatusCode.Unauthorized, await Me(address, revoked));
                    Assert.Equal(HttpStatusCode.OK, await Me(address, surviving));

                    // Expiry is authoritative in the database, not just the browser ticket.
                    await using (var inspect = new RacDbContext(options))
                    {
                        var active = await inspect.UserSessions.SingleAsync();
                        active.ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(-1);
                        await inspect.SaveChangesAsync();
                    }
                    Assert.Equal(HttpStatusCode.Unauthorized, await Me(address, surviving));

                    var freshCookies = new CookieContainer();
                    using var fresh = new HttpClient(new HttpClientHandler { CookieContainer = freshCookies })
                        { BaseAddress = address };
                    var current = await Login(fresh, freshCookies);
                    Assert.Equal(HttpStatusCode.OK, await Me(address, current));
                    Assert.Equal(HttpStatusCode.Unauthorized, await Me(address, surviving));
                    await using var final = new RacDbContext(options);
                    Assert.Single(await final.UserSessions.ToListAsync());
                }
                finally { await restarted.StopAsync(); }
            }
        }
        finally
        {
            keys.Delete(true);
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private sealed class TestFactory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }
}