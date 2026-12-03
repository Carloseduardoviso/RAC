using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacAgentIndividualMemoryHttpTests
{
    [Fact]
    public async Task RealBearerTokensIsolateAnaRebecaCarlosAndRejectRevokedOrPausedAgents()
    {
        if (!OperatingSystem.IsWindows()) return;
        var cs = @"Server=(localdb)\MSSQLLocalDB;Database=RAC_INDIVIDUAL_HTTP_"
            + Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True";
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
        await using var db = new RacDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            var now = DateTimeOffset.UtcNow;
            var anaMessage = Guid.NewGuid();
            var rebecaMessage = Guid.NewGuid();
            var carlosMessage = Guid.NewGuid();
            var unrelatedMessage = Guid.NewGuid();
            db.AgentMessages.AddRange(
                new RacAgentMessageRecord { Id = anaMessage, CorrelationId = Guid.NewGuid(), Sender = "daniel", Recipient = "ana", Kind = "Report", Content = "Ana only", CreatedUtc = now },
                new RacAgentMessageRecord { Id = rebecaMessage, CorrelationId = Guid.NewGuid(), Sender = "gabriel", Recipient = "rebeca", Kind = "Report", Content = "Rebeca only", CreatedUtc = now },
                new RacAgentMessageRecord { Id = carlosMessage, CorrelationId = Guid.NewGuid(), Sender = "miguel", Recipient = "carlos", Kind = "Report", Content = "Carlos only", CreatedUtc = now },
                new RacAgentMessageRecord { Id = unrelatedMessage, CorrelationId = Guid.NewGuid(), Sender = "lucas", Recipient = "rafael", Kind = "Report", Content = "Unrelated", CreatedUtc = now });
            var taskIds = new Dictionary<string, Guid>();
            foreach (var name in new[] { "ana", "rebeca", "carlos" })
            {
                var taskId = Guid.NewGuid();
                taskIds.Add(name, taskId);
                db.AgentTasks.Add(new RacAgentTaskRecord
                {
                    Id = taskId, Leader = name, Specialist = "daniel",
                    Description = "Synthetic isolated task", Status = "Pending",
                    Attempts = 0, UpdatedUtc = now
                });
            }
            await db.SaveChangesAsync();
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o => o.UseSqlServer(cs));
            builder.Services.AddRacAuthentication(true);
            builder.Services.AddRacAgentAuthentication();
            builder.Services.AddSingleton<RacAnaRecentReview>();
            builder.Services.AddSingleton<RacAgentMessageStore>();
            builder.Services.AddSingleton<CarlosRafaelEvidenceReader>();
            builder.Services.AddSingleton<CarlosSamuelEvidenceReader>();
            builder.Services.AddSingleton<CarlosMiguelEvidenceReader>();
            builder.Services.AddSingleton<CarlosFinancialEvidenceService>();
            await using var app = builder.Build();
            app.UseRacSecurity();
            app.MapRacAgentAuthentication();
            await app.StartAsync();
            try
            {
                var activation = new RacAgentHomologationStore(app.Services.GetRequiredService<IDbContextFactory<RacDbContext>>());
                foreach (var id in new[] { "ana", "rebeca", "carlos" })
                    await activation.StartAsync(id, 15, default); // Disposable test DB only.
                using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
                const string route = "/api/agents/me/memory";
                using (var anonymous = await http.GetAsync(route))
                    Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "racag1.invalid.invalid");
                using (var invalid = await http.GetAsync(route))
                    Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);

                using var scope = app.Services.CreateScope();
                var credentials = scope.ServiceProvider.GetRequiredService<RacAgentCredentialStore>();
                var issued = new Dictionary<string, RacAgentCredentialStore.IssuedCredential>();
                foreach (var id in new[] { "ana", "rebeca", "carlos" })
                    issued[id] = await credentials.IssueAsync(id, 1, default);

                foreach (var id in new[] { "ana", "rebeca", "carlos" })
                {
                    http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issued[id].Token);
                    using var coordination = await http.GetAsync("/api/agents/me/coordination/review");
                    Assert.Equal(id == "ana" ? HttpStatusCode.OK : HttpStatusCode.Forbidden, coordination.StatusCode);
                    if (id == "ana")
                    {
                        using var result = System.Text.Json.JsonDocument.Parse(await coordination.Content.ReadAsStringAsync());
                        Assert.False(result.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                    }
                    using var risk = await http.GetAsync($"/api/agents/me/risk/review?rafaelTask={Guid.NewGuid()}&samuelTask={Guid.NewGuid()}&miguelTask={Guid.NewGuid()}");
                    Assert.Equal(id == "carlos" ? HttpStatusCode.OK : HttpStatusCode.Forbidden, risk.StatusCode);
                    if (id == "carlos")
                    {
                        using var result = System.Text.Json.JsonDocument.Parse(await risk.Content.ReadAsStringAsync());
                        Assert.False(result.RootElement.GetProperty("tradingAuthorized").GetBoolean());
                    }
                }

                // Authorization is enforced by endpoint policies, not only handler checks.
                http.DefaultRequestHeaders.Add("X-RAC-CSRF", "1");
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issued["ana"].Token);
                using (var deniedBibliography = await http.PostAsJsonAsync(
                    $"/api/agents/me/collective-bibliography/{Guid.NewGuid()}", new { EvidenceId = "knowledge:1" }))
                    Assert.Equal(HttpStatusCode.Forbidden, deniedBibliography.StatusCode);
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issued["rebeca"].Token);
                using (var permissionCheck = await http.GetAsync("/api/agents/me/permissions"))
                {
                    Assert.Equal(HttpStatusCode.OK, permissionCheck.StatusCode);
                    using var permissionJson = System.Text.Json.JsonDocument.Parse(await permissionCheck.Content.ReadAsStringAsync());
                    Assert.Contains("research", permissionJson.RootElement.GetProperty("capabilities").EnumerateArray().Select(x => x.GetString()));
                }
                using (var allowedBibliography = await http.PostAsJsonAsync(
                    $"/api/agents/me/collective-bibliography/{Guid.NewGuid()}", new { EvidenceId = "knowledge:1" }))
                    Assert.NotEqual(HttpStatusCode.Forbidden, allowedBibliography.StatusCode);

                var anaExecutor = new RacAnaAdvisoryCycle(null!, null!);
                var rebecaExecutor = new RebecaMarketAdvisoryPublisher(null!, null!);
                var carlosExecutor = new CarlosFinancialAdvisoryPublisher(null!, null!);
                var executorAccess = new RacIndividualExecutorMemoryAccess(
                    new RacCollectiveExecutorBoundary(anaExecutor, rebecaExecutor, carlosExecutor),
                    new RacIndividualMemoryReader(scope.ServiceProvider.GetRequiredService<IDbContextFactory<RacDbContext>>()));
                var executors = new Dictionary<string, object>
                {
                    ["ana"] = anaExecutor, ["rebeca"] = rebecaExecutor, ["carlos"] = carlosExecutor
                };
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => executorAccess.ReadAsync(new object(), 20, default));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => executorAccess.ReadAsync("ana", 20, default));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => executorAccess.ReadAsync(
                    new RacAnaAdvisoryCycle(null!, null!), 20, default));
                var expectedMessages = new Dictionary<string, Guid>
                {
                    ["ana"] = anaMessage, ["rebeca"] = rebecaMessage, ["carlos"] = carlosMessage
                };
                foreach (var id in new[] { "ana", "rebeca", "carlos" })
                {
                    http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issued[id].Token);
                    using var response = await http.GetAsync(route + "?limit=20");
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                    var root = body.RootElement;
                    Assert.Equal(id, root.GetProperty("memberId").GetString());
                    var message = Assert.Single(root.GetProperty("messages").EnumerateArray());
                    Assert.Equal(expectedMessages[id].ToString(), message.GetProperty("id").GetString());
                    var task = Assert.Single(root.GetProperty("tasks").EnumerateArray());
                    Assert.Equal(taskIds[id].ToString(), task.GetProperty("id").GetString());
                    var executorSnapshot = await executorAccess.ReadAsync(executors[id], 20, default);
                    Assert.Equal(id, executorSnapshot.MemberId);
                    Assert.Equal(expectedMessages[id], Assert.Single(executorSnapshot.Messages).Id);
                    Assert.Equal(taskIds[id], Assert.Single(executorSnapshot.Tasks).Id);
                    Assert.NotEqual(unrelatedMessage.ToString(), message.GetProperty("id").GetString());
                    using var zero = await http.GetAsync(route + "?limit=0");
                    Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
                    using var excessive = await http.GetAsync(route + "?limit=501");
                    Assert.Equal(HttpStatusCode.BadRequest, excessive.StatusCode);
                }

                Assert.True(await credentials.RevokeAsync("ana", issued["ana"].Id, default));
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issued["ana"].Token);
                using (var revoked = await http.GetAsync(route))
                    Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);

                var rebeca = await db.OrganizationMembers.SingleAsync(x => x.Id == "rebeca");
                rebeca.State = "PAUSED";
                await db.SaveChangesAsync();
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issued["rebeca"].Token);
                using (var paused = await http.GetAsync(route))
                    Assert.Equal(HttpStatusCode.Unauthorized, paused.StatusCode);
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => executorAccess.ReadAsync(rebecaExecutor, 20, default));
                var carlosMember = await db.OrganizationMembers.SingleAsync(x => x.Id == "carlos");
                carlosMember.Role = "RESEARCH";
                await db.SaveChangesAsync();
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => executorAccess.ReadAsync(carlosExecutor, 20, default));
                carlosMember.Role = "RISK";
                await db.SaveChangesAsync();

                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issued["carlos"].Token);
                using (var unaffected = await http.GetAsync(route))
                    Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
                Assert.False(await db.CollectiveMemoryReviews.AnyAsync());
                Assert.False(await db.TestnetOrders.AnyAsync());
                Assert.False(await db.Orders.AnyAsync());
            }
            finally { await app.StopAsync(); }
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
