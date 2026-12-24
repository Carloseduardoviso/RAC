using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Api.Services;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacInstrumentCatalogHistoryHttpTests
{
    private const string Route = "/api/admin/instrument-catalog/history";
    private const string Password = "synthetic-stage11-history-fixture-only";
    private const string Previous = "20261222195000_AgentEventOutboxCheckpoint";
    private const string Adoption = "20261222200000_InstrumentArchive";
    private static readonly string SourceDigest = new('A', 64);

    private static RacInstrumentRevision Revision(DateTimeOffset observed, string symbol = "DEMO3") =>
        new(new RacInstrumentIdentity("B3", symbol, RacAssetClass.Equity, "BRL", null),
            1, "synthetic-hidden-source", SourceDigest, observed, observed, observed, null,
            "synthetic-calendar", 2, 0, .01m, 1m, 2);

    [Fact]
    public async Task Missing_schema_fails_closed_then_admin_can_read_migrated_history_without_account_data()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var f = await Fixture.CreateAsync(Previous);
        await using var app = await f.StartAsync();
        try
        {
            using var anonymous = Client(app);
            using (var denied = await anonymous.GetAsync(Route))
                Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            foreach (var role in new[] { "operator", "reviewer", "viewer" })
            {
                using var other = Client(app);
                await Login(other, role);
                using var denied = await other.GetAsync(Route);
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            }

            using var admin = Client(app);
            await Login(admin, "owner");
            using (var unavailable = await admin.GetAsync(Route))
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
                Assert.True(unavailable.Headers.CacheControl!.NoStore);
                string body = await unavailable.Content.ReadAsStringAsync();
                Assert.DoesNotContain("connection", body, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("InstrumentRevisions", body, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(f.DatabaseName, body);
            }

            await using (var db = f.Db())
                await db.GetService<IMigrator>().MigrateAsync(Adoption);

            DateTimeOffset sourceTime = DateTimeOffset.UtcNow.AddDays(-2);
            var receipt = await f.Store().AppendAsync(Revision(sourceTime), default);
            using (var response = await admin.GetAsync(Route))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.True(response.Headers.CacheControl!.NoStore);
                string body = await response.Content.ReadAsStringAsync();
                using var json = JsonDocument.Parse(body);
                var root = json.RootElement;
                var expected = new[] { "mode", "status", "asOfUtc", "recordedThroughId",
                    "maxEvidenceAgeDays", "instruments", "findings", "evidenceSha256",
                    "operationallyVerified", "tradingAuthorized" };
                Assert.Equal(expected.Order(StringComparer.Ordinal), root.EnumerateObject()
                    .Select(p => p.Name).Order(StringComparer.Ordinal));
                Assert.Equal("CATALOG_READ_ONLY", root.GetProperty("mode").GetString());
                Assert.Equal("CATALOG_REVIEW_ONLY", root.GetProperty("status").GetString());
                Assert.Equal(receipt.ReceiptId, root.GetProperty("recordedThroughId").GetInt64());
                Assert.Equal(365, root.GetProperty("maxEvidenceAgeDays").GetInt32());
                Assert.False(root.GetProperty("tradingAuthorized").GetBoolean());
                Assert.False(root.GetProperty("operationallyVerified").GetBoolean());
                var listing = Assert.Single(root.GetProperty("instruments").EnumerateArray());
                Assert.Equal("B3", listing.GetProperty("market").GetString());
                Assert.Equal("DEMO3", listing.GetProperty("symbol").GetString());
                Assert.Equal("Equity", listing.GetProperty("assetClass").GetString());
                Assert.Equal("BRL", listing.GetProperty("quoteCurrency").GetString());
                Assert.Equal(1, listing.GetProperty("version").GetInt64());
                Assert.True(listing.GetProperty("metadataComplete").GetBoolean());
                Assert.False(listing.GetProperty("operationallyVerified").GetBoolean());
                Assert.False(listing.GetProperty("tradingAuthorized").GetBoolean());
                Assert.DoesNotContain("synthetic-hidden-source", body);
                Assert.DoesNotContain(SourceDigest, body);
                Assert.DoesNotContain("sourceEvidenceSha256", body);
                Assert.DoesNotContain("revisionJson", body);
                Assert.DoesNotContain("accountId", body);
            }
            Assert.Equal(1, await f.CountAsync());
        }
        finally { await app.StopAsync(); }
    }


    [Fact]
    public async Task Historical_cutoff_is_stable_after_backfill_and_query_and_mutation_are_bounded()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var f = await Fixture.CreateAsync(Adoption);
        var now = DateTimeOffset.UtcNow;
        var observed = now.AddDays(-3);
        var asOf = now.AddDays(-2);
        var first = await f.Store().AppendAsync(Revision(observed), default);
        await using var app = await f.StartAsync();
        try
        {
            using var admin = Client(app);
            await Login(admin, "owner");
            string historical = History(asOf, first.ReceiptId);
            var old = await ReadAsync(admin, historical);
            var later = await f.Store().AppendAsync(Revision(observed) with
            {
                SourceEvidenceSha256 = new string('B', 64), PriceTick = .02m
            }, default);
            var replay = await ReadAsync(admin, historical);
            Assert.Equal(old.GetProperty("evidenceSha256").GetString(), replay.GetProperty("evidenceSha256").GetString());
            Assert.Single(replay.GetProperty("instruments").EnumerateArray());
            var update = await ReadAsync(admin, History(asOf, later.ReceiptId));
            Assert.Empty(update.GetProperty("instruments").EnumerateArray());
            Assert.Contains(update.GetProperty("findings").EnumerateArray(),
                x => x.GetString() == "CONFLICTING_VERSION:B3:DEMO3");
            Assert.Equal(2, await f.CountAsync());

            string asOfText = Format(asOf);
            foreach (var query in new[]
            {
                "?asOf=" + asOfText, "?watermark=1", "?asOf=" + asOfText + "&watermark=1&extra=x",
                "?asOf=" + asOfText + "&asOf=" + asOfText + "&watermark=1",
                "?AsOf=" + asOfText + "&watermark=1",
                "?asOf=bad&watermark=1", "?asOf=" + asOfText + "&watermark=-1",
                "?asOf=" + asOfText + "&watermark=01",
                "?asOf=" + asOfText + "&watermark=9223372036854775808",
                "?asOf=" + asOfText + "&watermark=999999",
                "?asOf=" + Format(now.AddDays(1)) + "&watermark=1",
                "?asOf=" + Format(now.AddDays(-366)) + "&watermark=1"
            })
            {
                using var invalid = await admin.GetAsync(Route + query);
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                Assert.True(invalid.Headers.CacheControl!.NoStore);
                Assert.DoesNotContain("instruments", await invalid.Content.ReadAsStringAsync());
            }
            // A zero watermark is an explicit empty history, not a fallback to latest.
            var empty = await ReadAsync(admin, History(asOf, 0));
            Assert.Empty(empty.GetProperty("instruments").EnumerateArray());
            Assert.Equal(0, empty.GetProperty("recordedThroughId").GetInt64());

            using (var request = new HttpRequestMessage(HttpMethod.Get, Route)
                { Content = JsonContent.Create(new { ownerId = Guid.NewGuid() }) })
            using (var denied = await admin.SendAsync(request))
                Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
            foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete, HttpMethod.Patch })
            {
                using var request = new HttpRequestMessage(method, Route) { Content = JsonContent.Create(new { }) };
                using var denied = await admin.SendAsync(request);
                Assert.Contains(denied.StatusCode, new[] { HttpStatusCode.MethodNotAllowed, HttpStatusCode.Forbidden });
            }
            Assert.Equal(2, await f.CountAsync());
        }
        finally { await app.StopAsync(); }
    }


    [Fact]
    public async Task Invalid_stored_payload_returns_generic_503_without_fallback_to_previous()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var f = await Fixture.CreateAsync(Adoption);
        var at = DateTimeOffset.UtcNow.AddDays(-1);
        var first = await f.Store().AppendAsync(Revision(at), default);
        await using (var db = f.Db())
        {
            const string payload = "{}";
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO rac_catalog.InstrumentRevisions
                    (RevisionSha256, Market, Symbol, Version, AvailableUtc, RevisionJson)
                VALUES(REPLICATE('F',64),'B3','DEMO3',2,{at},{payload});
                """);
        }
        await using var app = await f.StartAsync();
        try
        {
            using var admin = Client(app);
            await Login(admin, "owner");
            using var unavailable = await admin.GetAsync(Route);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            Assert.True(unavailable.Headers.CacheControl!.NoStore);
            string body = await unavailable.Content.ReadAsStringAsync();
            Assert.DoesNotContain("DEMO3", body);
            Assert.DoesNotContain(SourceDigest, body);
            Assert.DoesNotContain("InvalidDataException", body);
            var old = await ReadAsync(admin, History(at.AddHours(1), first.ReceiptId));
            Assert.Single(old.GetProperty("instruments").EnumerateArray());
            Assert.Equal(2, await f.CountAsync());
        }
        finally { await app.StopAsync(); }
    }

    [Fact]
    public void Presentation_rejects_over_cap_instruments_or_findings_instead_of_truncation()
    {
        var now = DateTimeOffset.UtcNow;
        var revisions = Enumerable.Range(0, 1001).Select(i => Revision(now, $"D{i:D4}")).ToArray();
        var catalog = RacInstrumentCatalog.Build(revisions, now, TimeSpan.FromDays(365));
        Assert.Equal(1001, catalog.Instruments.Count);
        Assert.Throws<InvalidDataException>(() => RacInstrumentCatalogReviewQuery.Project(
            new RacInstrumentCatalogArchiveStore.Snapshot(1001, catalog, new string('A', 64))));
        var findingsOnly = catalog with
        {
            Instruments = [],
            Findings = Enumerable.Range(0, 1001).Select(i => $"STALE_METADATA:B3:D{i:D4}").ToArray()
        };
        Assert.Throws<InvalidDataException>(() => RacInstrumentCatalogReviewQuery.Project(
            new RacInstrumentCatalogArchiveStore.Snapshot(1001, findingsOnly, new string('A', 64))));
    }


    [Fact]
    public async Task Session_changed_after_authentication_cannot_publish_catalog_history()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var f = await Fixture.CreateAsync(Adoption);
        var observed = DateTimeOffset.UtcNow.AddDays(-2);
        var first = await f.Store().AppendAsync(Revision(observed), default);
        Func<Task>? change = null;
        int afterAuth = 0;
        await using var app = await f.StartAsync(async () =>
        {
            var callback = change;
            if (callback is null) return;
            afterAuth++;
            await callback();
        });
        try
        {
            foreach (var scenario in new[] { "revoked", "expired", "role", "disabled", "password", "name" })
            {
                using var owner = Client(app);
                await Login(owner, "owner");
                string route = scenario == "revoked" ? Route : History(observed.AddHours(1), first.ReceiptId);
                var before = await ReadAsync(owner, route);
                Assert.Single(before.GetProperty("instruments").EnumerateArray());
                change = async () =>
                {
                    await using var db = f.Db();
                    var user = await db.Users.SingleAsync(x => x.NormalizedUserName == "OWNER");
                    switch (scenario)
                    {
                        case "revoked":
                            await db.UserSessions.Where(x => x.UserId == user.Id).ExecuteDeleteAsync();
                            break;
                        case "expired":
                            await db.UserSessions.Where(x => x.UserId == user.Id).ExecuteUpdateAsync(
                                q => q.SetProperty(x => x.ExpiresUtc, DateTimeOffset.UtcNow.AddMinutes(-1)));
                            break;
                        case "role": user.Role = RacRoles.Operator; break;
                        case "disabled": user.Enabled = false; break;
                        case "password": user.PasswordHash = new PasswordHasher<RacUser>().HashPassword(user, "rotated-fixture-only"); break;
                        case "name": user.UserName = "renamed-fixture"; user.NormalizedUserName = "RENAMED-FIXTURE"; break;
                    }
                    await db.SaveChangesAsync();
                };
                using var denied = await owner.GetAsync(route);
                change = null;
                Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
                Assert.True(denied.Headers.CacheControl?.NoStore);
                string body = await denied.Content.ReadAsStringAsync();
                Assert.DoesNotContain("DEMO3", body);
                Assert.DoesNotContain("instruments", body, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("evidenceSha256", body, StringComparison.OrdinalIgnoreCase);

                await using var reset = f.Db();
                var restored = await reset.Users.SingleAsync(x => x.NormalizedUserName ==
                    (scenario == "name" ? "RENAMED-FIXTURE" : "OWNER"));
                restored.UserName = "owner";
                restored.NormalizedUserName = "OWNER";
                restored.Role = RacRoles.Administrator;
                restored.Enabled = true;
                if (scenario == "password") restored.PasswordHash = new PasswordHasher<RacUser>().HashPassword(restored, Password);
                await reset.UserSessions.Where(x => x.UserId == restored.Id).ExecuteDeleteAsync();
                await reset.SaveChangesAsync();
            }
            Assert.Equal(6, afterAuth);
            Assert.Equal(1, await f.CountAsync());
        }
        finally { await app.StopAsync(); }
    }
    private static string Format(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string History(DateTimeOffset asOf, long watermark) =>
        Route + "?asOf=" + Format(asOf) + "&watermark=" + watermark.ToString(CultureInfo.InvariantCulture);

    private static async Task<JsonElement> ReadAsync(HttpClient client, string route)
    {
        using var response = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static HttpClient Client(WebApplication app)
    {
        var client = new HttpClient(new HttpClientHandler { UseCookies = true, AllowAutoRedirect = false })
        { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
        return client;
    }

    private static async Task Login(HttpClient client, string username)
    {
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { userName = username, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public string DatabaseName { get; } = "RAC_STAGE11_CATALOG_HTTP_TEST_" + Guid.NewGuid().ToString("N");
        private string ConnectionString => new SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\MSSQLLocalDB", InitialCatalog = DatabaseName,
            IntegratedSecurity = true, TrustServerCertificate = true, Pooling = false, ConnectTimeout = 20
        }.ConnectionString;
        public RacDbContext Db() => new(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(ConnectionString).Options);
        public RacInstrumentCatalogArchiveStore Store() => new(() => new SqlConnection(ConnectionString));

        public static async Task<Fixture> CreateAsync(string migration)
        {
            var f = new Fixture();
            try
            {
                await using var db = f.Db();
                await db.GetService<IMigrator>().MigrateAsync(migration);
                var hasher = new PasswordHasher<RacUser>();
                foreach (var (name, role) in new[]
                {
                    ("owner", RacRoles.Administrator), ("operator", RacRoles.Operator),
                    ("reviewer", RacRoles.RiskReviewer), ("viewer", RacRoles.Viewer)
                })
                {
                    var user = new RacUser { UserName = name, NormalizedUserName = name.ToUpperInvariant(),
                        Role = role, PasswordHash = "" };
                    user.PasswordHash = hasher.HashPassword(user, Password);
                    db.Users.Add(user);
                }
                await db.SaveChangesAsync();
                return f;
            }
            catch { await f.DisposeAsync(); throw; }
        }

        public async Task<WebApplication> StartAsync(Func<Task>? afterHistoryAuthentication = null)
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o => o.UseSqlServer(ConnectionString));
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddRacAuthentication(true);
            var app = builder.Build();
            app.UseRacSecurity();
            if (afterHistoryAuthentication is not null)
                app.Use(async (context, next) =>
                {
                    // A deliberately scheduled committed change after the real cookie
                    // middleware/authorization and before the history handler starts.
                    if (context.Request.Path.Value == Route && context.User.Identity?.IsAuthenticated == true &&
                        context.User.IsInRole(RacRoles.Administrator))
                        await afterHistoryAuthentication();
                    await next(context);
                });
            app.MapRacAuthentication();
            app.MapRacInstrumentCatalogHistoryEndpoint();
            await app.StartAsync();
            return app;
        }

        public async Task<int> CountAsync()
        {
            await using var connection = new SqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM rac_catalog.InstrumentRevisions";
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        public async ValueTask DisposeAsync()
        {
            await using var db = Db();
            await db.Database.EnsureDeletedAsync();
        }
    }
}
