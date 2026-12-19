using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacAgentAdminHttpTests
{
    [Fact]
    public async Task AdminOnlyCanInspectIssueAndRevokeCredentialsWithoutTrading()
    {
        if (!OperatingSystem.IsWindows()) return;
        var cs = @"Server=(localdb)\MSSQLLocalDB;Database=RAC_AGENT_ADMIN_HTTP_"
            + Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True";
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
        await using var db = new RacDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            var password = Guid.NewGuid().ToString("N");
            var hasher = new PasswordHasher<RacUser>();
            foreach (var role in new[] { RacRoles.Administrator, RacRoles.Operator })
            {
                var user = new RacUser { UserName = role, NormalizedUserName = role.ToUpperInvariant(),
                    Role = role, PasswordHash = "" };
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
                using var human = new HttpClient(new HttpClientHandler { UseCookies = true })
                    { BaseAddress = new Uri(app.Urls.Single()) };
                human.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
                using (var denied = await human.GetAsync("/api/admin/agents"))
                    Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
                using (var login = await human.PostAsJsonAsync("/api/auth/login",
                    new { UserName = RacRoles.Operator, Password = password }))
                    Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                using (var denied = await human.GetAsync("/api/admin/agents"))
                    Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
                using (var denied = await human.PostAsJsonAsync("/api/agents/ana/credentials",
                    new { LifetimeDays = 1 }))
                    Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

                using (var login = await human.PostAsJsonAsync("/api/auth/login",
                    new { UserName = RacRoles.Administrator, Password = password }))
                    Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                using (var status = await human.GetAsync("/api/admin/agents"))
                {
                    Assert.Equal(HttpStatusCode.OK, status.StatusCode);
                    Assert.True(status.Headers.CacheControl!.NoStore);
                    using var body = System.Text.Json.JsonDocument.Parse(await status.Content.ReadAsStringAsync());
                    Assert.Equal(3, body.RootElement.GetProperty("agents").GetArrayLength());
                    Assert.All(body.RootElement.GetProperty("agents").EnumerateArray(),
                        row => Assert.Equal("REGISTERED", row.GetProperty("state").GetString()));
                    Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                    Assert.DoesNotContain("secretHash", await status.Content.ReadAsStringAsync(),
                        StringComparison.OrdinalIgnoreCase);
                }
                var activation = new RacAgentHomologationStore(app.Services.GetRequiredService<IDbContextFactory<RacDbContext>>());
                foreach (var id in new[] { "ana", "rebeca", "carlos" })
                    await activation.StartAsync(id, 15, default); // Disposable test DB only.
                var issued = new Dictionary<string, (Guid Id, string Token)>();
                foreach (var id in new[] { "ana", "rebeca", "carlos" })
                {
                    using var response = await human.PostAsJsonAsync(
                        "/api/agents/" + id + "/credentials", new { LifetimeDays = 1 });
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    using var body = System.Text.Json.JsonDocument.Parse(
                        await response.Content.ReadAsStringAsync());
                    issued[id] = (body.RootElement.GetProperty("id").GetGuid(),
                        body.RootElement.GetProperty("token").GetString()!);
                }
                using (var status = await human.GetAsync("/api/admin/agents"))
                {
                    Assert.Equal(HttpStatusCode.OK, status.StatusCode);
                    var text = await status.Content.ReadAsStringAsync();
                    Assert.All(issued.Values, c => Assert.DoesNotContain(c.Token, text));
                }
                using var agent = new HttpClient { BaseAddress = human.BaseAddress };
                using (var ambiguous = new HttpRequestMessage(HttpMethod.Get, "/api/agents/me"))
                {
                    Assert.True(ambiguous.Headers.TryAddWithoutValidation("Authorization",
                        new[] { "Bearer " + issued["ana"].Token, "Bearer " + issued["ana"].Token }));
                    using var rejected = await agent.SendAsync(ambiguous);
                    Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
                }
                foreach (var id in issued.Keys)
                {
                    agent.DefaultRequestHeaders.Authorization =
                        new AuthenticationHeaderValue("Bearer", issued[id].Token);
                    using var me = await agent.GetAsync("/api/agents/me");
                    Assert.Equal(HttpStatusCode.OK, me.StatusCode);
                    using var body = System.Text.Json.JsonDocument.Parse(
                        await me.Content.ReadAsStringAsync());
                    Assert.Equal(id, body.RootElement.GetProperty("agentId").GetString());
                    Assert.False(body.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                    using var memory = await agent.GetAsync("/api/agents/me/memory");
                    Assert.Equal(HttpStatusCode.OK, memory.StatusCode);
                    using var snapshot = System.Text.Json.JsonDocument.Parse(
                        await memory.Content.ReadAsStringAsync());
                    Assert.Equal(id, snapshot.RootElement.GetProperty("memberId").GetString());
                }
                human.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
                using (var blocked = await human.DeleteAsync(
                    "/api/agents/ana/credentials/" + issued["ana"].Id.ToString("D")))
                    Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
                human.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
                using (var revoked = await human.DeleteAsync(
                    "/api/agents/ana/credentials/" + issued["ana"].Id.ToString("D")))
                    Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
                agent.DefaultRequestHeaders.Authorization =
                    new AuthenticationHeaderValue("Bearer", issued["ana"].Token);
                using (var revoked = await agent.GetAsync("/api/agents/me"))
                    Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);

                await app.StopAsync();
                var restartBuilder = WebApplication.CreateBuilder();
                restartBuilder.WebHost.UseUrls("http://127.0.0.1:0");
                restartBuilder.Services.AddDbContextFactory<RacDbContext>(o => o.UseSqlServer(cs));
                restartBuilder.Services.AddRacAuthentication(true);
                restartBuilder.Services.AddRacAgentAuthentication();
                await using var restarted = restartBuilder.Build();
                restarted.UseRacSecurity();
                restarted.MapRacAuthentication();
                restarted.MapRacAgentAuthentication();
                await restarted.StartAsync();
                try
                {
                using var restartedAgent = new HttpClient { BaseAddress = new Uri(restarted.Urls.Single()) };
                foreach (var id in new[] { "rebeca", "carlos" })
                {
                    restartedAgent.DefaultRequestHeaders.Authorization =
                        new AuthenticationHeaderValue("Bearer", issued[id].Token);
                    using var stillValid = await restartedAgent.GetAsync("/api/agents/me");
                    Assert.Equal(HttpStatusCode.OK, stillValid.StatusCode);
                }
                using var scope = restarted.Services.CreateScope();
                var credentials = scope.ServiceProvider.GetRequiredService<RacAgentCredentialStore>();
                foreach (var id in new[] { "rebeca", "carlos" })
                    Assert.True(await credentials.RevokeAsync(id, issued[id].Id, default));
                foreach (var id in issued.Keys)
                    (await db.OrganizationMembers.SingleAsync(m => m.Id == id)).State = "REGISTERED";
                await db.SaveChangesAsync();
                foreach (var id in issued.Keys)
                {
                    restartedAgent.DefaultRequestHeaders.Authorization =
                        new AuthenticationHeaderValue("Bearer", issued[id].Token);
                    using var invalid = await restartedAgent.GetAsync("/api/agents/me");
                    Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
                }
                Assert.False(await db.Orders.AnyAsync());
                Assert.False(await db.TestnetOrders.AnyAsync());
                Assert.Equal(3, await db.AgentCredentials.CountAsync(x => x.RevokedUtc != null));
                }
                finally { await restarted.StopAsync(); }
            }
            finally { await app.StopAsync(); }
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}