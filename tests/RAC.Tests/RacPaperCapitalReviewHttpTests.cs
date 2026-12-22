using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Api.Services;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacPaperCapitalReviewHttpTests
{
    private const string Route = "/api/admin/paper/capital-review";
    private const string FixturePassword = "synthetic-stage12-http-fixture-only";

    [Fact]
    public async Task Owner_only_get_returns_minimal_paper_summary_and_no_store()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var fixture = await Fixture.CreateAsync();
        await using var app = await fixture.StartAsync();
        try
        {
            using var anonymous = Client(app);
            using (var denied = await anonymous.GetAsync(Route))
                Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

            foreach (var userName in new[] { "operator", "reviewer", "viewer" })
            {
                using var other = Client(app);
                await Login(other, userName);
                using var denied = await other.GetAsync(Route);
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
                Assert.DoesNotContain("cashBrl", await denied.Content.ReadAsStringAsync());
            }

            using var owner = Client(app);
            await Login(owner, "owner");
            await using var db = fixture.Db();
            var before = await db.PaperAccounts.AsNoTracking().SingleAsync();

            using (var response = await owner.GetAsync(Route))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.True(response.Headers.CacheControl!.NoStore);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var root = json.RootElement;
                var expected = new[]
                {
                    "mode", "currency", "status", "asOfUtc", "accountUpdatedUtc", "riskLocked",
                    "cashBrl", "totalContributionsBrl", "ledgerReconciled", "fillCount", "closedTrades",
                    "realizedNetProfitBrl", "closedFeesBrl", "tradingAuthorized", "transferAuthorized",
                    "riskIncreaseAuthorized", "independentReviewAuthenticated"
                };
                Assert.Equal(expected.Order(StringComparer.Ordinal), root.EnumerateObject()
                    .Select(x => x.Name).Order(StringComparer.Ordinal));
                Assert.Equal("PAPER", root.GetProperty("mode").GetString());
                Assert.Equal("BRL", root.GetProperty("currency").GetString());
                Assert.Equal("TREASURY_EVIDENCE_REQUIRED", root.GetProperty("status").GetString());
                Assert.True(root.GetProperty("ledgerReconciled").GetBoolean());
                Assert.Equal(101.78m, root.GetProperty("cashBrl").GetDecimal());
                Assert.Equal(100m, root.GetProperty("totalContributionsBrl").GetDecimal());
                Assert.Equal(1.78m, root.GetProperty("realizedNetProfitBrl").GetDecimal());
                Assert.Equal(.22m, root.GetProperty("closedFeesBrl").GetDecimal());
                Assert.Equal(2, root.GetProperty("fillCount").GetInt32());
                Assert.Equal(1, root.GetProperty("closedTrades").GetInt32());
                foreach (var flag in expected.TakeLast(4))
                    Assert.False(root.GetProperty(flag).GetBoolean());
            }

            foreach (var target in new[] { Route + "?environment=REAL", Route + "?independentRiskReviewApproved=true", Route + "/" })
            {
                using var invalid = await owner.GetAsync(target);
                Assert.Contains(invalid.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.NotFound });
                Assert.DoesNotContain("cashBrl", await invalid.Content.ReadAsStringAsync());
            }
            using (var request = new HttpRequestMessage(HttpMethod.Get, Route)
                { Content = JsonContent.Create(new { independentRiskReviewApproved = true }) })
            using (var response = await owner.SendAsync(request))
            {
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                Assert.True(response.Headers.CacheControl!.NoStore);
            }

            owner.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
            using (var noCsrf = await owner.PostAsJsonAsync(Route, new { optIn = true }))
                Assert.Contains(noCsrf.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.MethodNotAllowed });
            owner.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
            foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete, HttpMethod.Patch })
            {
                using var request = new HttpRequestMessage(method, Route)
                    { Content = JsonContent.Create(new { optIn = true }) };
                using var denied = await owner.SendAsync(request);
                // Existing RAC fallback authorization denies unmatched mutation routes before routing can return 405.
                Assert.Contains(denied.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.MethodNotAllowed });
                Assert.DoesNotContain("cashBrl", await denied.Content.ReadAsStringAsync());
            }

            var after = await db.PaperAccounts.AsNoTracking().SingleAsync();
            Assert.Equal(before.RowVersion, after.RowVersion);
            Assert.Equal(before.CashBrl, after.CashBrl);
            Assert.Equal(2, await db.PaperFills.CountAsync());
        }
        finally { await app.StopAsync(); }
    }

    [Fact]
    public async Task Multiple_enabled_administrators_cannot_receive_unowned_paper_balance()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var fixture = await Fixture.CreateAsync();
        await using var app = await fixture.StartAsync();
        try
        {
            using var first = Client(app);
            await Login(first, "owner");
            using (var accepted = await first.GetAsync(Route))
                Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

            await using var db = fixture.Db();
            var secondUser = await db.Users.SingleAsync(u => u.UserName == "second-admin");
            secondUser.Enabled = true;
            await db.SaveChangesAsync();
            using var second = Client(app);
            await Login(second, "second-admin");

            foreach (var client in new[] { first, second })
            {
                using var rejected = await client.GetAsync(Route);
                Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
                Assert.True(rejected.Headers.CacheControl!.NoStore);
                string body = await rejected.Content.ReadAsStringAsync();
                Assert.DoesNotContain("cashBrl", body);
                Assert.DoesNotContain("101.78", body);
            }

            secondUser.Enabled = false;
            await db.SaveChangesAsync();
            using (var restored = await first.GetAsync(Route))
                Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
            using (var disabled = await second.GetAsync(Route))
                Assert.Equal(HttpStatusCode.Unauthorized, disabled.StatusCode);
        }
        finally { await app.StopAsync(); }
    }

    [Fact]
    public async Task Unreconciled_or_absent_paper_data_returns_no_monetary_metrics()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var fixture = await Fixture.CreateAsync();
        await using var app = await fixture.StartAsync();
        try
        {
            using var owner = Client(app);
            await Login(owner, "owner");
            await using var db = fixture.Db();
            var exit = await db.PaperFills.SingleAsync(f => f.Side == "SELL");
            exit.RealizedPnlBrl = 500m;
            await db.SaveChangesAsync();

            await AssertEmptySummary(owner, "LEDGER_NOT_RECONCILED");
            var account = await db.PaperAccounts.SingleAsync();
            account.UpdatedUtc = DateTimeOffset.UtcNow.AddHours(-2);
            await db.SaveChangesAsync();
            await AssertEmptySummary(owner, "CAPITAL_EVIDENCE_STALE");
            db.PaperAccounts.Remove(account);
            await db.SaveChangesAsync();
            await AssertEmptySummary(owner, "PAPER_ACCOUNT_MISSING");
        }
        finally { await app.StopAsync(); }
    }

    private static async Task AssertEmptySummary(HttpClient owner, string status)
    {
        using var response = await owner.GetAsync(Route);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal(status, root.GetProperty("status").GetString());
        Assert.False(root.GetProperty("ledgerReconciled").GetBoolean());
        foreach (var field in new[] { "cashBrl", "totalContributionsBrl", "fillCount", "closedTrades",
            "realizedNetProfitBrl", "closedFeesBrl" })
            Assert.Equal(JsonValueKind.Null, root.GetProperty(field).ValueKind);
        Assert.False(root.GetProperty("tradingAuthorized").GetBoolean());
    }

    private static HttpClient Client(WebApplication app)
    {
        var client = new HttpClient(new HttpClientHandler { UseCookies = true, AllowAutoRedirect = false })
        { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
        return client;
    }

    private static async Task Login(HttpClient client, string userName)
    {
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { userName, password = FixturePassword });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }


    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string cs = @"Server=(localdb)\MSSQLLocalDB;Database=RAC_STAGE12_CAPITAL_HTTP_TEST_" +
            Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True";
        public RacDbContext Db() => new(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options);
        public static async Task<Fixture> CreateAsync()
        {
            var f = new Fixture();
            try
            {
                await using var db = f.Db();
                await db.Database.EnsureCreatedAsync();
                var hasher = new PasswordHasher<RacUser>();
                foreach (var (name, role, enabled) in new[]
                {
                    ("owner", RacRoles.Administrator, true), ("second-admin", RacRoles.Administrator, false),
                    ("operator", RacRoles.Operator, true), ("reviewer", RacRoles.RiskReviewer, true),
                    ("viewer", RacRoles.Viewer, true)
                })
                {
                    var user = new RacUser { UserName = name, NormalizedUserName = name.ToUpperInvariant(),
                        Role = role, Enabled = enabled, PasswordHash = "" };
                    user.PasswordHash = hasher.HashPassword(user, FixturePassword);
                    db.Users.Add(user);
                }
                var now = DateTimeOffset.UtcNow;
                db.PaperAccounts.Add(new PaperAccount
                {
                    Id = 1, CashBrl = 101.78m, TotalContributionsBrl = 100m, LastEquityBrl = 101.78m,
                    DailyStartEquityBrl = 100m, PeakEquityBrl = 101.78m, UpdatedUtc = now
                });
                db.PaperFills.AddRange(
                    new PaperFill { Symbol = "BTCUSDT", Side = "BUY", Reason = "synthetic", Quantity = 1m,
                        PriceBrl = 10m, FeeBrl = .10m, ExecutedUtc = now.AddMinutes(-3), SignalClosedUtc = now.AddMinutes(-4) },
                    new PaperFill { Symbol = "BTCUSDT", Side = "SELL", Reason = "synthetic", Quantity = 1m,
                        PriceBrl = 12m, FeeBrl = .12m, RealizedPnlBrl = 1.78m,
                        ExecutedUtc = now.AddMinutes(-1), SignalClosedUtc = now.AddMinutes(-2) });
                await db.SaveChangesAsync();
                return f;
            }
            catch { await f.DisposeAsync(); throw; }
        }

        public async Task<WebApplication> StartAsync()
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o => o.UseSqlServer(cs));
            builder.Services.AddRacAuthentication(true);
            var app = builder.Build();
            app.UseRacSecurity();
            app.MapRacAuthentication();
            app.MapRacPaperCapitalReviewEndpoint();
            await app.StartAsync();
            return app;
        }

        public async ValueTask DisposeAsync()
        {
            await using var db = Db();
            await db.Database.EnsureDeletedAsync();
        }
    }
}
