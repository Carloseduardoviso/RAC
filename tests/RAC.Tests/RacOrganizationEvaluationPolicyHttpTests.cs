using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOrganizationEvaluationPolicyHttpTests
{
    [Fact]
    public async Task OwnerOnlyTemporalPolicyIsAuditedAndDoesNotAuthorizeTrading()
    {
        if (!OperatingSystem.IsWindows()) return;
        var cs = @"Server=(localdb)\MSSQLLocalDB;Database=RAC_EVALUATION_POLICY_HTTP_"
            + Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True";
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
        await using var db = new RacDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            const string password = "isolated-test-password-not-for-production";
            var hasher = new PasswordHasher<RacUser>();
            foreach (var role in new[] { RacRoles.Administrator, RacRoles.Operator, RacRoles.RiskReviewer })
            {
                var user = new RacUser { UserName = role,
                    NormalizedUserName = role.ToUpperInvariant(), Role = role, PasswordHash = "" };
                user.PasswordHash = hasher.HashPassword(user, password);
                db.Users.Add(user);
            }
            await db.SaveChangesAsync();

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o => o.UseSqlServer(cs));
            builder.Services.AddRacAuthentication(true);
            builder.Services.AddRacAgentAuthentication();
            await using var app = builder.Build();
            app.UseRacSecurity();
            app.MapRacAuthentication();
            app.MapRacAgentAuthentication();
            await app.StartAsync();
            try
            {
                using var client = new HttpClient(new HttpClientHandler { UseCookies = true })
                    { BaseAddress = new Uri(app.Urls.Single()) };
                const string path = "/api/admin/organization/evaluation-policy";
                using (var denied = await client.GetAsync(path))
                    Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
                client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
                foreach (var role in new[] { RacRoles.Operator, RacRoles.RiskReviewer })
                {
                    using (var login = await client.PostAsJsonAsync("/api/auth/login",
                        new { UserName = role, Password = password }))
                        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                    using (var denied = await client.GetAsync(path))
                        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
                    using (var denied = await client.PostAsJsonAsync(path,
                        new { IntervalSeconds = 120, RequiredGaps = 3 }))
                        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
                }
                using (var login = await client.PostAsJsonAsync("/api/auth/login",
                    new { UserName = RacRoles.Administrator, Password = password }))
                    Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                using (var read = await client.GetAsync(path))
                {
                    Assert.Equal(HttpStatusCode.OK, read.StatusCode);
                    Assert.True(read.Headers.CacheControl!.NoStore);
                    using var body = JsonDocument.Parse(await read.Content.ReadAsStringAsync());
                    Assert.False(body.RootElement.GetProperty("configured").GetBoolean());
                    Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                }
                client.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
                using (var denied = await client.PostAsJsonAsync(path,
                    new { IntervalSeconds = 120, RequiredGaps = 3 }))
                    Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
                client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
                using (var invalid = await client.PostAsJsonAsync(path,
                    new { IntervalSeconds = 59, RequiredGaps = 3 }))
                    Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                using (var invalid = await client.PostAsJsonAsync(path,
                    new { IntervalSeconds = 120 }))
                    Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                DateTimeOffset recorded;
                using (var created = await client.PostAsJsonAsync(path,
                    new { IntervalSeconds = 120, RequiredGaps = 3 }))
                {
                    Assert.Equal(HttpStatusCode.OK, created.StatusCode);
                    Assert.True(created.Headers.CacheControl!.NoStore);
                    using var body = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
                    Assert.True(body.RootElement.GetProperty("changed").GetBoolean());
                    Assert.Equal(120, body.RootElement.GetProperty("intervalSeconds").GetInt32());
                    Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                    recorded = body.RootElement.GetProperty("recordedUtc").GetDateTimeOffset();
                }
                using (var stale = await client.PostAsJsonAsync(path,
                    new { IntervalSeconds = 240, RequiredGaps = 4 }))
                    Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
                using (var noChange = await client.PostAsJsonAsync(path,
                    new { IntervalSeconds = 120, RequiredGaps = 3, ExpectedRecordedUtc = recorded }))
                {
                    Assert.Equal(HttpStatusCode.OK, noChange.StatusCode);
                    using var body = JsonDocument.Parse(await noChange.Content.ReadAsStringAsync());
                    Assert.False(body.RootElement.GetProperty("changed").GetBoolean());
                }
                using (var changed = await client.PostAsJsonAsync(path,
                    new { IntervalSeconds = 240, RequiredGaps = 4, ExpectedRecordedUtc = recorded }))
                {
                    Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
                    using var body = JsonDocument.Parse(await changed.Content.ReadAsStringAsync());
                    Assert.True(body.RootElement.GetProperty("changed").GetBoolean());
                }
                Assert.Equal(2, await db.OrganizationEvaluationPolicyChanges.CountAsync());
                Assert.False(await db.TestnetOrders.AnyAsync());
                Assert.False(await db.Orders.AnyAsync());
                Assert.Equal(240, (await db.OrganizationEvaluationPolicies.SingleAsync()).IntervalSeconds);
            }
            finally { await app.StopAsync(); }
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
