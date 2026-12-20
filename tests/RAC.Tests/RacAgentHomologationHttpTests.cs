using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacAgentHomologationHttpTests
{
    [Fact]
    public async Task TemporaryActivationIsAdminOnlyAuditedAndRevokesTokensOnStop()
    {
        if (!OperatingSystem.IsWindows()) return;
        var cs = @"Server=(localdb)\MSSQLLocalDB;Database=RAC_AGENT_HOMOLOGATION_"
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
            builder.Services.AddSingleton<RacAgentHeartbeatMonitor>();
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
                var activity = "/api/admin/agents/activity";
                var budget="/api/admin/organization/compute-budget";
                Assert.Equal(HttpStatusCode.Unauthorized,(await human.GetAsync(budget)).StatusCode);
                using (var deniedActivity = await human.GetAsync(activity))
                    Assert.Equal(HttpStatusCode.Unauthorized, deniedActivity.StatusCode);
                var start = "/api/admin/agents/ana/homologation/start";
                using (var denied = await human.PostAsJsonAsync(start, new { Minutes = 5 }))
                    Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode); // Anonymous request fails closed.
                using (var diagnosticDenied = await human.PostAsJsonAsync(
                    "/api/admin/agents/ana/diagnostics", new { Token = "invalid" }))
                    Assert.Equal(HttpStatusCode.Unauthorized, diagnosticDenied.StatusCode);
                human.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
                using (var denied = await human.PostAsJsonAsync(start, new { Minutes = 5 }))
                    Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
                using (var login = await human.PostAsJsonAsync("/api/auth/login",
                    new { UserName = RacRoles.Operator, Password = password }))
                    Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                using (var denied = await human.PostAsJsonAsync(start, new { Minutes = 5 }))
                    Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
                using (var deniedActivity = await human.GetAsync(activity))
                    Assert.Equal(HttpStatusCode.Forbidden, deniedActivity.StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden,(await human.PostAsJsonAsync(budget,new { ApprovedUnits=10L })).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden,(await human.GetAsync(budget)).StatusCode);
                using (var login = await human.PostAsJsonAsync("/api/auth/login",
                    new { UserName = RacRoles.Administrator, Password = password }))
                    Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                Assert.Equal(HttpStatusCode.OK,(await human.PostAsJsonAsync(budget,new { ApprovedUnits=10L })).StatusCode);
                Assert.Equal(HttpStatusCode.Conflict,(await human.PostAsJsonAsync(budget,new { ApprovedUnits=20L })).StatusCode);
                Assert.Equal(HttpStatusCode.BadRequest,(await human.PostAsJsonAsync(budget,new { ApprovedUnits=-1L,ExpectedUnits=10L })).StatusCode);
                using(var response=await human.GetAsync(budget))
                {
                    Assert.Equal(HttpStatusCode.OK,response.StatusCode);
                    Assert.True(response.Headers.CacheControl?.NoStore);
                    var payload=await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                    Assert.Equal(10L,payload.GetProperty("approvedUnits").GetInt64());
                    Assert.False(payload.GetProperty("tradingAuthorized").GetBoolean());
                }
                var audit=await db.OrganizationComputeBudgetChanges.AsNoTracking().SingleAsync();
                Assert.Equal(await db.Users.Where(x=>x.Role==RacRoles.Administrator).Select(x=>x.Id).SingleAsync(),audit.OwnerId);
                using (var observed = await human.GetAsync(activity))
                {
                    Assert.Equal(HttpStatusCode.OK, observed.StatusCode);
                    Assert.True(observed.Headers.CacheControl?.NoStore);
                    var payload = await observed.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                    Assert.Equal(21, payload.GetProperty("agents").GetArrayLength());
                    Assert.False(payload.GetProperty("tradingAuthorized").GetBoolean());
                    foreach (var member in payload.GetProperty("agents").EnumerateArray())
                    {
                        Assert.True(member.TryGetProperty("reportsTo", out _));
                        Assert.True(member.TryGetProperty("asset", out _));
                        Assert.Equal(0, member.GetProperty("messagesSent").GetInt32());
                        Assert.Equal(0, member.GetProperty("taskCounts").GetArrayLength());
                        Assert.False(member.TryGetProperty("credentialId", out _));
                        var state = member.GetProperty("heartbeat");
                        Assert.Equal(member.GetProperty("id").GetString(), state.GetProperty("agentId").GetString());
                        Assert.Equal("NOT_OBSERVED", state.GetProperty("status").GetString());
                        Assert.Equal(System.Text.Json.JsonValueKind.Null, state.GetProperty("lastSeenUtc").ValueKind);
                        Assert.Equal(0, state.GetProperty("successes").GetInt64());
                        Assert.Equal(0, state.GetProperty("failures").GetInt64());
                        Assert.False(state.GetProperty("tradingAuthorized").GetBoolean());
                    }
                }
                app.Services.GetRequiredService<RacAgentHeartbeatMonitor>().ReportSucceeded("ana");
                using (var observed = await human.GetAsync(activity))
                {
                    Assert.Equal(HttpStatusCode.OK, observed.StatusCode);
                    var payload = await observed.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                    var agents = payload.GetProperty("agents").EnumerateArray().ToArray();
                    Assert.Equal("IDLE", agents.Single(x => x.GetProperty("id").GetString() == "ana")
                        .GetProperty("heartbeat").GetProperty("status").GetString());
                    Assert.Equal(1, agents.Single(x => x.GetProperty("id").GetString() == "ana")
                        .GetProperty("heartbeat").GetProperty("successes").GetInt64());
                    Assert.All(agents.Where(x => x.GetProperty("id").GetString() != "ana"), x =>
                        Assert.Equal("NOT_OBSERVED", x.GetProperty("heartbeat").GetProperty("status").GetString()));
                }
                var monitor = app.Services.GetRequiredService<RacAgentHeartbeatMonitor>();
                var ids = RAC.Application.RacOrganization.All.Select(a => a.Id).ToArray();
                foreach (var id in ids)
                {
                    monitor.ReportStarted(id);
                    if (id == "carlos") monitor.ReportFailed(id, new InvalidOperationException("private-test-marker"));
                    else if (id == "rebeca") monitor.ReportCancelled(id);
                    else monitor.ReportSucceeded(id);
                }
                using (var observed = await human.GetAsync(activity))
                {
                    Assert.Equal(HttpStatusCode.OK, observed.StatusCode);
                    Assert.True(observed.Headers.CacheControl?.NoStore);
                    var raw = await observed.Content.ReadAsStringAsync();
                    Assert.DoesNotContain("private-test-marker", raw);
                    var payload = System.Text.Json.JsonDocument.Parse(raw);
                    using (payload)
                    {
                        Assert.False(payload.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                        var agents = payload.RootElement.GetProperty("agents").EnumerateArray().ToArray();
                        Assert.Equal(21, agents.Length);
                        Assert.Equal(ids.OrderBy(x => x), agents.Select(x => x.GetProperty("id").GetString()!).OrderBy(x => x));
                        foreach (var member in agents)
                        {
                            var id = member.GetProperty("id").GetString();
                            var state = member.GetProperty("heartbeat");
                            Assert.Equal(id == "carlos" ? "FAILED" : id == "rebeca" ? "STOPPED" : "IDLE", state.GetProperty("status").GetString());
                            Assert.False(state.GetProperty("tradingAuthorized").GetBoolean());
                            Assert.Equal(id == "carlos" ? 1L : 0L, state.GetProperty("failures").GetInt64());
                            Assert.Equal(id == "ana" ? 2L : id is "carlos" or "rebeca" ? 0L : 1L, state.GetProperty("successes").GetInt64());
                        }
                    }
                }
                using (var preissued = await human.PostAsJsonAsync("/api/agents/ana/credentials", new { LifetimeDays = 1 }))
                    Assert.Equal(HttpStatusCode.Conflict, preissued.StatusCode);
                using (var invalid = await human.PostAsJsonAsync(start, new { Minutes = 16 }))
                    Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                using (var invalid = await human.PostAsJsonAsync("/api/admin/agents/market-btc/homologation/start", new { Minutes = 5 }))
                    Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                using (var started = await human.PostAsJsonAsync(start, new { Minutes = 5 }))
                {
                    Assert.Equal(HttpStatusCode.OK, started.StatusCode);
                    var payload = await started.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                    Assert.Equal("ACTIVE", payload.GetProperty("state").GetString());
                    Assert.False(payload.GetProperty("tradingAuthorized").GetBoolean());
                }
                using (var denied = await human.PostAsJsonAsync(start, new { Minutes = 5 }))
                    Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
                string token;
                Guid credentialId;
                using (var issued = await human.PostAsJsonAsync("/api/agents/ana/credentials", new { LifetimeDays = 30 }))
                {
                    Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
                    var payload = await issued.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                    token = payload.GetProperty("token").GetString()!;
                    credentialId = payload.GetProperty("id").GetGuid();
                    Assert.True(payload.GetProperty("expiresUtc").GetDateTimeOffset() < DateTimeOffset.UtcNow.AddMinutes(6));
                }
                using var agent = new HttpClient { BaseAddress = human.BaseAddress };
                agent.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using (var me = await agent.GetAsync("/api/agents/me"))
                {
                    Assert.Equal(HttpStatusCode.OK, me.StatusCode);
                    var payload = await me.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                    Assert.Equal("ana", payload.GetProperty("agentId").GetString());
                    Assert.False(payload.GetProperty("tradingAuthorized").GetBoolean());
                }
                using (var permissions = await agent.GetAsync("/api/agents/me/permissions"))
                {
                    Assert.Equal(HttpStatusCode.OK, permissions.StatusCode);
                    var access = await permissions.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                    var capabilities = access.GetProperty("capabilities").EnumerateArray()
                        .Select(x => x.GetString()).ToArray();
                    Assert.Contains("coordination", capabilities);
                    Assert.Contains("collective.review", capabilities);
                    Assert.DoesNotContain("research", capabilities);
                    Assert.DoesNotContain("risk", capabilities);
                    Assert.False(access.GetProperty("financialTrading").GetBoolean());
                    Assert.False(access.GetProperty("testnetOrders").GetBoolean());
                }
                using (var memory = await agent.GetAsync("/api/agents/me/memory"))
                    Assert.Equal(HttpStatusCode.OK, memory.StatusCode);
                using (var diagnostic = await human.PostAsJsonAsync(
                    "/api/admin/agents/ana/diagnostics", new { Token = token }))
                {
                    Assert.Equal(HttpStatusCode.OK, diagnostic.StatusCode);
                    var result = await diagnostic.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                    Assert.Equal("ana", result.GetProperty("agentId").GetString());
                    Assert.Equal("COORDINATION", result.GetProperty("role").GetString());
                    Assert.True(result.GetProperty("authenticated").GetBoolean());
                    Assert.True(result.GetProperty("memoryAccessible").GetBoolean());
                    Assert.False(result.GetProperty("tradingAuthorized").GetBoolean());
                    Assert.True(result.GetProperty("messageCount").GetInt32() >= 0);
                }
                using (var wrongIdentity = await human.PostAsJsonAsync(
                    "/api/admin/agents/rebeca/diagnostics", new { Token = token }))
                    Assert.Equal(HttpStatusCode.Unauthorized, wrongIdentity.StatusCode);
                using (var stopped = await human.PostAsJsonAsync("/api/admin/agents/ana/homologation/stop", new { }))
                    Assert.Equal(HttpStatusCode.OK, stopped.StatusCode);
                using (var revoked = await agent.GetAsync("/api/agents/me"))
                    Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
                await using var verify = new RacDbContext(options);
                Assert.Equal("REGISTERED", (await verify.OrganizationMembers.SingleAsync(x => x.Id == "ana")).State);
                Assert.NotNull((await verify.AgentCredentials.SingleAsync(x => x.Id == credentialId)).RevokedUtc);
                var history = await verify.OrganizationLifecycle.Where(x => x.MemberId == "ana")
                    .OrderByDescending(x => x.Id).Take(2).ToListAsync();
                Assert.Equal("HOMOLOGATION_STOP", history[0].Reason);
                Assert.StartsWith("HOMOLOGATION_START:", history[1].Reason);
                Assert.Equal(0, await verify.TestnetOrders.CountAsync());

                // Simulate a previously issued lease expiring while the API was offline.
                using (var restarted = await human.PostAsJsonAsync(start, new { Minutes = 5 }))
                    Assert.Equal(HttpStatusCode.OK, restarted.StatusCode);
                string secondToken;
                using (var secondIssue = await human.PostAsJsonAsync("/api/agents/ana/credentials", new { LifetimeDays = 1 }))
                {
                    Assert.Equal(HttpStatusCode.OK, secondIssue.StatusCode);
                    secondToken = (await secondIssue.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>())
                        .GetProperty("token").GetString()!;
                }
                verify.OrganizationLifecycle.Add(new RacOrganizationLifecycle {
                    MemberId = "ana", State = "ACTIVE",
                    Reason = "HOMOLOGATION_START:" + DateTimeOffset.UtcNow.AddMinutes(-1).UtcDateTime.ToString("O"),
                    RecordedUtc = DateTimeOffset.UtcNow
                });
                await verify.SaveChangesAsync();
                agent.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secondToken);
                using (var expired = await agent.GetAsync("/api/agents/me"))
                    Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
                var worker = new RacAgentHomologationExpiryWorker(
                    app.Services.GetRequiredService<IServiceScopeFactory>(),
                    Microsoft.Extensions.Logging.Abstractions.NullLogger<RacAgentHomologationExpiryWorker>.Instance);
                await worker.SweepAsync(default);
                await using var afterExpiry = new RacDbContext(options);
                Assert.Equal("REGISTERED",
                    (await afterExpiry.OrganizationMembers.SingleAsync(x => x.Id == "ana")).State);
                Assert.All(await afterExpiry.AgentCredentials.Where(x => x.AgentId == "ana").ToListAsync(),
                    x => Assert.NotNull(x.RevokedUtc));
                Assert.Equal(0, await afterExpiry.TestnetOrders.CountAsync());
                Assert.Equal(0, await afterExpiry.Orders.CountAsync());
            }
            finally { await app.StopAsync(); }
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
