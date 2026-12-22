using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

/// <summary>
/// HTTP integration against a subprocess and a randomly named disposable SQL database.
/// Never points at operational RAC and never creates Binance orders.
/// </summary>
public sealed class ProductionRiskPolicyHttpHomologationTests
{
    private static readonly TimeSpan StartupLimit = TimeSpan.FromSeconds(35);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Users_roles_csrf_reviews_and_session_revocation_work_over_http(bool throughWeb)
    {
        if (!OperatingSystem.IsWindows()) return;
        var dbName = "RAC_MVP1513_HTTP_" + Guid.NewGuid().ToString("N");
        var connection = @"Server=(localdb)\MSSQLLocalDB;Database=" + dbName +
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True";
        var options = new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(connection, sql => sql.CommandTimeout(30)).Options;
        var password = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(20));
        var hasher = new PasswordHasher<RacUser>();
        var names = new[] { ("admin", RacRoles.Administrator),
            ("reviewer", RacRoles.RiskReviewer), ("viewer", RacRoles.Viewer) };
        var seedIds = new Dictionary<string, Guid>();
        Process? child = null;
        Process? web = null;
        using var anonymous = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            await using (var db = new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                foreach (var (name, role) in names)
                {
                    var user = new RacUser { UserName = name,
                        NormalizedUserName = name.ToUpperInvariant(),
                        Role = role, PasswordHash = "" };
                    user.PasswordHash = hasher.HashPassword(user, password);
                    seedIds[name] = user.Id;
                    db.Users.Add(user);
                }
                await db.SaveChangesAsync();
            }
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            var folder = Path.GetDirectoryName(typeof(RAC.Api.Services.ProductionRiskPolicyEndpoints)
                .Assembly.Location)!;
            var apiDll = Path.Combine(folder, "RAC.Api.dll");
            Assert.True(File.Exists(apiDll), "Missing API binary for isolated HTTP homologation.");
            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = folder, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.ArgumentList.Add(apiDll);
            start.ArgumentList.Add("--urls");
            start.ArgumentList.Add("http://127.0.0.1:" + port);
            start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
            start.Environment["RAC_SQLSERVER_CONNECTION"] = connection;
            start.Environment["Rac__MarketData__Enabled"] = "false";
            child = Process.Start(start);
            Assert.NotNull(child);
            var baseUrl = "http://127.0.0.1:" + port;
            var ready = false;
            var startAt = Stopwatch.StartNew();
            while (startAt.Elapsed < StartupLimit && !child.HasExited)
            {
                try
                {
                    var response = await anonymous.GetAsync(baseUrl + "/api/health");
                    if (response.IsSuccessStatusCode) { ready = true; break; }
                }
                catch (HttpRequestException) { }
                catch (TaskCanceledException) { }
                await Task.Delay(200);
            }
            Assert.True(ready, "Disposable API failed to become healthy.");
            if (throughWeb)
            {
                var output = new DirectoryInfo(AppContext.BaseDirectory);
                var webDll = Path.Combine(output.Parent!.Parent!.FullName,
                    "RAC.Web", output.Name, "RAC.Web.dll");
                if (!File.Exists(webDll))
                {
                    var root = output;
                    while (root != null && !Directory.Exists(Path.Combine(root.FullName, "src", "RAC.Web")))
                        root = root.Parent;
                    Assert.NotNull(root);
                    webDll = Path.Combine(root.FullName, "src", "RAC.Web", "bin",
                        output.Parent!.Name, output.Name, "RAC.Web.dll");
                }
                Assert.True(File.Exists(webDll), "Build RAC.Web before HTTP homologation.");
                using var webListener = new TcpListener(IPAddress.Loopback, 0);
                webListener.Start();
                var webPort = ((IPEndPoint)webListener.LocalEndpoint).Port;
                webListener.Stop();
                var webStart = new ProcessStartInfo("dotnet") { WorkingDirectory = Path.GetDirectoryName(webDll)!, UseShellExecute = false };
                webStart.ArgumentList.Add(webDll);
                webStart.ArgumentList.Add("--urls");
                webStart.ArgumentList.Add("http://127.0.0.1:" + webPort);
                webStart.Environment["RacApi__BaseUrl"] = baseUrl;
                web = Process.Start(webStart);
                Assert.NotNull(web);
                baseUrl = "http://127.0.0.1:" + webPort;
                ready = false;
                startAt.Restart();
                while (startAt.Elapsed < StartupLimit && !web.HasExited)
                {
                    try { if ((await anonymous.GetAsync(baseUrl + "/api/health")).IsSuccessStatusCode) { ready = true; break; } }
                    catch (HttpRequestException) { }
                    catch (TaskCanceledException) { }
                    await Task.Delay(200);
                }
                Assert.True(ready, "Disposable Web proxy failed to become healthy.");
            }

            Assert.Equal(HttpStatusCode.Unauthorized,
                (await anonymous.GetAsync(baseUrl + "/api/risk/policies")).StatusCode);
            using var admin = new Session(baseUrl);
            using var reviewer = new Session(baseUrl);
            using var viewer = new Session(baseUrl);
            await admin.Login("admin", password);
            await reviewer.Login("reviewer", password);
            await viewer.Login("viewer", password);
            using var noCsrf = await admin.Client.PostAsJsonAsync(
                baseUrl + "/api/risk/policies", new { });
            Assert.Equal(HttpStatusCode.Forbidden, noCsrf.StatusCode);

            // New read-only operational monitoring endpoint uses the same
            // reviewer authorization. Never queries the real RAC database.
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await anonymous.GetAsync(baseUrl + "/api/risk/safety-monitoring")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await viewer.Client.GetAsync(baseUrl + "/api/risk/safety-monitoring")).StatusCode);
            var monitorResponse = await reviewer.Client.GetAsync(
                baseUrl + "/api/risk/safety-monitoring");
            Assert.Equal(HttpStatusCode.OK, monitorResponse.StatusCode);
            var monitorJson = await monitorResponse.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("READ_ONLY_SAFETY_DIAGNOSTICS",
                monitorJson.GetProperty("mode").GetString());
            Assert.False(monitorJson.GetProperty("realOrdersEnabled").GetBoolean());

            // MVP 1.5.17 PAPER dossier: authorization is independent of
            // the legacy /api/risk/review for the unrelated simulator.
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await anonymous.GetAsync(baseUrl + "/api/paper/risk-review")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await viewer.Client.GetAsync(baseUrl + "/api/paper/risk-review")).StatusCode);
            var dossierResponse = await reviewer.Client.GetAsync(
                baseUrl + "/api/paper/risk-review");
            Assert.Equal(HttpStatusCode.OK, dossierResponse.StatusCode);
            var dossier = await dossierResponse.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("READ_ONLY_PAPER_RISK_REVIEW",
                dossier.GetProperty("mode").GetString());
            Assert.Equal("NO_ACTIVE_PAPER_LOCK", dossier.GetProperty("status").GetString());
            Assert.False(dossier.GetProperty("reviewApproved").GetBoolean());
            Assert.False(dossier.GetProperty("unlockPermitted").GetBoolean());
            Assert.False(dossier.GetProperty("realOrdersEnabled").GetBoolean());
            Assert.False(dossier.GetProperty("testnetOrdersEnabled").GetBoolean());
            Assert.Equal(HttpStatusCode.OK,
                (await admin.Client.GetAsync(baseUrl + "/api/paper/risk-review")).StatusCode);
            // API fallback denies a method with no explicit route policy; Web blocks it at the proxy.
            Assert.Equal(throughWeb ? HttpStatusCode.NotFound : HttpStatusCode.Forbidden,
                (await admin.Post("/api/paper/risk-review",
                    new { approve = true, justification = "Should not exist" })).StatusCode);

            Assert.Equal(HttpStatusCode.Forbidden,
                (await viewer.Client.GetAsync(baseUrl + "/api/risk/policies")).StatusCode);
            Assert.Equal(HttpStatusCode.OK,
                (await reviewer.Client.GetAsync(baseUrl + "/api/risk/policies")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await reviewer.Post("/api/risk/policies/1/review",
                    new { approve = true, reason = "Review by non-admin should be refused." })).StatusCode);
            var limits = new { maximumCapitalUsdt = 100,
                maximumOrderUsdt = 10, maximumDailyLossPercent = 1,
                maximumDrawdownPercent = 10, maximumOpenPositions = 1,
                maximumOrdersPerHour = 3, maximumOrdersPerDay = 10,
                allowedSymbols = new[] { "BTCUSDT" } };
            Assert.Equal(HttpStatusCode.Forbidden,
                (await viewer.Post("/api/risk/policies", limits)).StatusCode);
            var created = await reviewer.Post("/api/risk/policies", limits);
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            var proposal = await created.Content.ReadFromJsonAsync<JsonElement>();
            var proposalId = proposal.GetProperty("id").GetInt64();
            Assert.Equal(HttpStatusCode.Forbidden,
                (await reviewer.Post("/api/risk/policies/" + proposalId + "/review",
                    new { approve = true, reason = "Reviewer must not approve." })).StatusCode);
            var reviewed = await admin.Post("/api/risk/policies/" + proposalId + "/review",
                new { approve = true, reason = "Independent administrator review for documentation." });
            Assert.Equal(HttpStatusCode.OK, reviewed.StatusCode);
            var reviewJson = await reviewed.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("REVIEWED_NO_TRADING_PERMISSION",
                reviewJson.GetProperty("status").GetString());
            Assert.False(reviewJson.GetProperty("orderPlacementEnabled").GetBoolean());
            Assert.Equal(HttpStatusCode.Conflict,
                (await admin.Post("/api/risk/policies/" + proposalId + "/review",
                    new { approve = true, reason = "Duplicate review should be rejected." })).StatusCode);
            var own = await admin.Post("/api/risk/policies", limits);
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);
            var ownId = (await own.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("id").GetInt64();
            Assert.Equal(HttpStatusCode.Conflict,
                (await admin.Post("/api/risk/policies/" + ownId + "/review",
                    new { approve = true, reason = "Self-approval should not be allowed." })).StatusCode);
            var report = await reviewer.Client.GetFromJsonAsync<JsonElement>(
                baseUrl + "/api/risk/policies");
            Assert.Equal(1, report.GetProperty("security")
                .GetProperty("reviewedDocumentOnly").GetInt32());
            Assert.Equal(1, report.GetProperty("security")
                .GetProperty("pendingReview").GetInt32());
            Assert.False(report.GetProperty("tradingEnabled").GetBoolean());

            // Authenticated PAPER recommendations in the disposable database only.
            string accountVersion;
            await using (var db = new RacDbContext(options))
            {
                var account = await db.PaperAccounts.SingleOrDefaultAsync(x => x.Id == 1);
                if (account == null) { account = new PaperAccount { Id = 1 }; db.PaperAccounts.Add(account); }
                account.Running = false;
                account.RiskLocked = true;
                account.CashBrl = 79m;
                await db.SaveChangesAsync();
                accountVersion = Convert.ToBase64String(account.RowVersion);
            }
            var decision = new { recommendation = "KEEP_LOCKED", justification = "Isolated authenticated risk review evidence.", accountVersion };
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Post("/api/paper/recovery-decision", decision)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await reviewer.Client.PostAsJsonAsync(baseUrl + "/api/paper/recovery-decision", decision)).StatusCode);
            var recorded = await reviewer.Post("/api/paper/recovery-decision", decision);
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
            var receipt = await recorded.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(receipt.GetProperty("recorded").GetBoolean());
            Assert.False(receipt.GetProperty("unlockPermitted").GetBoolean());
            Assert.False(receipt.GetProperty("realOrdersEnabled").GetBoolean());
            Assert.False(receipt.GetProperty("duplicate").GetBoolean());
            // A retry of the same authenticated POST must not create a second audit event.
            using (var retry = await reviewer.Post("/api/paper/recovery-decision", decision))
            {
                Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
                var retryReceipt = await retry.Content.ReadFromJsonAsync<JsonElement>();
                Assert.True(retryReceipt.GetProperty("recorded").GetBoolean());
                Assert.True(retryReceipt.GetProperty("duplicate").GetBoolean());
                Assert.False(retryReceipt.GetProperty("unlockPermitted").GetBoolean());
                Assert.False(retryReceipt.GetProperty("paperRunning").GetBoolean());
                Assert.False(retryReceipt.GetProperty("realOrdersEnabled").GetBoolean());
            }
            // Concurrent retries through the API or Web proxy must collapse to one event.
            var concurrent = await Task.WhenAll(Enumerable.Range(0, 4)
                .Select(_ => reviewer.Post("/api/paper/recovery-decision", decision)));
            foreach (var response in concurrent)
            {
                using (response)
                {
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    var concurrentReceipt = await response.Content.ReadFromJsonAsync<JsonElement>();
                    Assert.True(concurrentReceipt.GetProperty("recorded").GetBoolean());
                    Assert.True(concurrentReceipt.GetProperty("duplicate").GetBoolean());
                    Assert.False(concurrentReceipt.GetProperty("unlockPermitted").GetBoolean());
                    Assert.False(concurrentReceipt.GetProperty("realOrdersEnabled").GetBoolean());
                }
            }
            using (var adminReceipt = await admin.Post("/api/paper/recovery-decision", decision))
            {
                Assert.Equal(HttpStatusCode.OK, adminReceipt.StatusCode);
                Assert.False((await adminReceipt.Content.ReadFromJsonAsync<JsonElement>())
                    .GetProperty("duplicate").GetBoolean());
            }
            await using (var db = new RacDbContext(options))
            {
                var account = await db.PaperAccounts.AsNoTracking().SingleAsync(x => x.Id == 1);
                Assert.True(account.RiskLocked);
                Assert.False(account.Running);
                Assert.Equal(79m, account.CashBrl);
                Assert.Equal(accountVersion, Convert.ToBase64String(account.RowVersion));
                var decisions = await db.AuditEvents.AsNoTracking()
                    .Where(x => x.EventType == "PAPER_RECOVERY_DECISION")
                    .OrderBy(x => x.Id).ToArrayAsync();
                Assert.Equal(2, decisions.Length);
                foreach (var audit in decisions)
                {
                    using var evidence = JsonDocument.Parse(audit.Description);
                    var root = evidence.RootElement;
                    Assert.Equal("KEEP_LOCKED", root.GetProperty("Recommendation").GetString());
                    Assert.Equal(accountVersion, root.GetProperty("AccountVersion").GetString());
                    Assert.Equal(1, root.GetProperty("accountId").GetInt32());
                    Assert.False(root.GetProperty("paperRunning").GetBoolean());
                    Assert.True(root.GetProperty("paperRiskLocked").GetBoolean());
                    Assert.False(root.GetProperty("testnetEnabled").GetBoolean());
                    Assert.Equal(0, root.GetProperty("testnetOrders").GetInt32());
                    Assert.Equal(0, root.GetProperty("positions").GetArrayLength());
                    Assert.False(root.GetProperty("unlockPermitted").GetBoolean());
                    Assert.False(root.GetProperty("executionAuthorized").GetBoolean());
                    Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("reviewerId").GetString()));
                    Assert.Contains(root.GetProperty("reviewer").GetString(), new[] { "reviewer", "admin" });
                }
                Assert.Empty(await db.TestnetOrders.ToArrayAsync());
            }

            // Role/session is revalidated from SQL on each request.
            await using (var db = new RacDbContext(options))
            {
                var disabled = await db.Users.SingleAsync(u => u.Id == seedIds["reviewer"]);
                disabled.Enabled = false;
                await db.SaveChangesAsync();
            }
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await reviewer.Client.GetAsync(baseUrl + "/api/risk/policies")).StatusCode);
            await using (var db = new RacDbContext(options))
            {
                Assert.Equal(2, await db.ProductionRiskPolicies.CountAsync());
                Assert.Equal(3, await db.ProductionRiskPolicyAudits.CountAsync());
                Assert.Equal(0, await db.TestnetOrders.CountAsync());
            }
        }
        finally
        {
            if (web is { HasExited: false }) { web.Kill(entireProcessTree: true); await web.WaitForExitAsync(); }
            web?.Dispose();
            if (child is { HasExited: false })
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync();
            }
            child?.Dispose();
            await using var db = new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }

    private sealed class Session : IDisposable
    {
        private readonly string _baseUrl;
        public HttpClient Client { get; }
        public Session(string baseUrl)
        {
            _baseUrl = baseUrl;
            Client = new HttpClient(new HttpClientHandler {
                UseCookies = true, CookieContainer = new CookieContainer()
            }) { Timeout = TimeSpan.FromSeconds(10) };
        }
        public async Task Login(string user, string password)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                _baseUrl + "/api/auth/login") {
                Content = JsonContent.Create(new { userName = user, password })
            };
            request.Headers.TryAddWithoutValidation("X-RAC-CSRF", "1");
            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        public async Task<HttpResponseMessage> Post(string path, object json)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl + path) {
                Content = JsonContent.Create(json)
            };
            request.Headers.TryAddWithoutValidation("X-RAC-CSRF", "1");
            return await Client.SendAsync(request);
        }
        public void Dispose() => Client.Dispose();
    }
}
