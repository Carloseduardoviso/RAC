using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Api.Services;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class BrokerAccountMetadataSessionFenceHttpTests
{
    private const string Path = "/api/admin/broker-accounts";

    private sealed class NoProviderCalls : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            throw new InvalidOperationException("No provider network in this fixture.");
        }
    }

    private sealed class DelayAtCommand : DbCommandInterceptor
    {
        public string? Match;
        public bool Hit;
        private async Task PauseAsync(DbCommand command, CancellationToken ct)
        {
            if (Match is { } match && command.CommandText.Contains(match, StringComparison.Ordinal))
            {
                Match = null;
                Hit = true;
                await Task.Delay(TimeSpan.FromSeconds(7), ct);
            }
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
        { await PauseAsync(command, ct); return result; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        { await PauseAsync(command, ct); return result; }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly DbContextOptions<RacDbContext> options;
        private readonly string password = Guid.NewGuid().ToString("N") + "Aa!";
        public Guid OwnerId { get; } = Guid.NewGuid();
        public Guid AccountId { get; } = Guid.NewGuid();
        public WebApplication App { get; }
        public NoProviderCalls Handler { get; }
        public HttpClient ProviderClient { get; }
        public Func<Task>? AfterAuthentication;
        public bool FenceHookHit;
        public string Version { get; private set; } = "";
        public string AccountPath => Path + "/" + AccountId.ToString("D") + "/BINANCE/PAPER";

        private Fixture(DbContextOptions<RacDbContext> options, WebApplication app,
            NoProviderCalls handler, HttpClient providerClient)
        {
            this.options = options; App = app; Handler = handler; ProviderClient = providerClient;
        }

        private RacDbContext Context() => new(options);

        public static async Task<Fixture> CreateAsync(DelayAtCommand? delay = null)
        {
            // Test-only random LocalDB catalog, never any configured server or operational catalog.
            var cs = new SqlConnectionStringBuilder
            {
                DataSource = @"(localdb)\MSSQLLocalDB",
                InitialCatalog = "RAC_BROKER_SESSION_FENCE_" + Guid.NewGuid().ToString("N"),
                IntegratedSecurity = true, Encrypt = true, TrustServerCertificate = true,
                Pooling = false, ConnectTimeout = 15
            }.ConnectionString;
            var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var handler = new NoProviderCalls();
            var providerClient = new HttpClient(handler) { BaseAddress = new Uri("https://data-api.binance.vision/") };
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContextFactory<RacDbContext>(o =>
            { o.UseSqlServer(cs); if (delay is not null) o.AddInterceptors(delay); });
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddRacAuthentication(true);
            builder.Services.AddSingleton(new BinancePublicMarketClient(providerClient));
            builder.Services.AddBrokerAccountMetadata();
            builder.Services.AddSingleton<RacMarketDataService>();
            var app = builder.Build();
            var fixture = new Fixture(options, app, handler, providerClient);
            app.UseRacSecurity();
            app.Use(async (HttpContext context, RequestDelegate next) =>
            {
                if (context.Request.Path.StartsWithSegments(Path) && fixture.AfterAuthentication is { } callback)
                {
                    fixture.AfterAuthentication = null;
                    Assert.True(context.User.Identity?.IsAuthenticated);
                    Assert.True(context.User.IsInRole(RacRoles.Administrator));
                    fixture.FenceHookHit = true;
                    await callback();
                }
                await next(context);
            });
            app.MapRacAuthentication();
            app.MapBrokerAccountMetadataEndpoints();
            try
            {
                await using var db = fixture.Context();
                await db.Database.MigrateAsync();
                var user = new RacUser { Id = fixture.OwnerId, UserName = "fixture-owner",
                    NormalizedUserName = "FIXTURE-OWNER", Role = RacRoles.Administrator, PasswordHash = "" };
                user.PasswordHash = new PasswordHasher<RacUser>().HashPassword(user, fixture.password);
                db.Users.Add(user);
                var now = DateTimeOffset.UtcNow;
                var row = new BrokerAccountMetadataRecord
                {
                    AccountId = fixture.AccountId, OwnerId = fixture.OwnerId, Provider = "BINANCE",
                    Environment = BrokerEnvironment.Paper, State = BrokerAccountState.Disabled,
                    DisplayName = "Synthetic-only", ReferenceCurrency = "BRL", CreatedUtc = now, UpdatedUtc = now
                };
                db.BrokerAccountMetadata.Add(row);
                await db.SaveChangesAsync();
                // Existing SQL trigger requires creation disabled; enable via a second audited write.
                row.State = BrokerAccountState.PaperPublicReadEnabled;
                row.UpdatedUtc = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync();
                fixture.Version = Convert.ToBase64String(row.Version);
                await app.StartAsync();
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }

        public async Task<HttpClient> LoginAsync()
        {
            var client = new HttpClient(new HttpClientHandler { UseCookies = true, AllowAutoRedirect = false })
                { BaseAddress = new Uri(App.Urls.Single()) };
            client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
            using var login = await client.PostAsJsonAsync("/api/auth/login", new { UserName = "fixture-owner", Password = password });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            return client;
        }

        public async Task ApplyFaultAsync(string fault)
        {
            await using var db = Context();
            if (fault is "revoke" or "replace")
            {
                await db.UserSessions.Where(x => x.UserId == OwnerId).ExecuteDeleteAsync();
                if (fault == "replace")
                {
                    db.UserSessions.Add(new RacUserSession { Id = Guid.NewGuid(), UserId = OwnerId,
                        ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1) });
                    await db.SaveChangesAsync();
                }
                return;
            }
            var user = await db.Users.SingleAsync(x => x.Id == OwnerId);
            if (fault == "downgrade") user.Role = RacRoles.Operator;
            else if (fault == "password") user.PasswordHash = new PasswordHasher<RacUser>().HashPassword(user, Guid.NewGuid().ToString("N") + "Aa!");
            else if (fault == "disable") user.Enabled = false;
            else throw new ArgumentException("Unknown fixture fault.");
            await db.SaveChangesAsync();
        }

        public async Task ExpireSoonAsync()
        {
            await using var db = Context();
            var session = await db.UserSessions.SingleAsync(x => x.UserId == OwnerId);
            session.ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(5);
            await db.SaveChangesAsync();
        }

        public Task<HttpResponseMessage> CallAsync(HttpClient client, string target) => target switch
        {
            "list" => client.GetAsync(Path),
            "providers" => client.GetAsync(Path + "/providers"),
            "get" => client.GetAsync(AccountPath),
            "diagnostic" => client.GetAsync(AccountPath + "/public-feed-status"),
            "create" => client.PostAsJsonAsync(Path, new { provider = "BINANCE", environment = "PAPER",
                displayName = "Synthetic-new", referenceCurrency = "BRL" }),
            "update" => client.PutAsJsonAsync(AccountPath, new { displayName = "Synthetic-renamed",
                referenceCurrency = "USDT", state = "DISABLED", version = Version }),
            "noop" => client.PutAsJsonAsync(AccountPath, new { displayName = "Synthetic-only",
                referenceCurrency = "BRL", state = "PAPER_PUBLIC_READ_ENABLED", version = Version }),
            _ => throw new ArgumentException("Unknown fixture target.")
        };

        public async Task AssertForbiddenUnchangedAsync(HttpResponseMessage response)
        {
            var body = await response.Content.ReadAsStringAsync();
            await using var db = Context();
            var rows = await db.BrokerAccountMetadata.AsNoTracking().ToArrayAsync();
            var audits = await db.BrokerAccountMetadataEvents.AsNoTracking().CountAsync();
            Assert.Equal(0, Handler.Calls);
            Assert.False(await db.Orders.AnyAsync());
            Assert.False(await db.TestnetOrders.AnyAsync());
            var unchanged = rows.Length == 1 && rows[0].AccountId == AccountId &&
                rows[0].DisplayName == "Synthetic-only" && rows[0].ReferenceCurrency == "BRL" &&
                rows[0].State == BrokerAccountState.PaperPublicReadEnabled &&
                Convert.ToBase64String(rows[0].Version) == Version && audits == 2;
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden && unchanged,
                $"Expected 403 and unchanged metadata/audit; got {(int)response.StatusCode}, rows={rows.Length}, audit={audits}, unchanged={unchanged}.");
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.True(string.IsNullOrWhiteSpace(body));
        }

        public async ValueTask DisposeAsync()
        {
            try { await App.StopAsync(); }
            finally
            {
                try { await App.DisposeAsync(); }
                finally
                {
                    ProviderClient.Dispose();
                    await using var db = Context();
                    await db.Database.EnsureDeletedAsync();
                }
            }
        }
    }

    [Theory]
    [InlineData("list", "revoke")]
    [InlineData("providers", "downgrade")]
    [InlineData("get", "replace")]
    [InlineData("diagnostic", "password")]
    [InlineData("create", "revoke")]
    [InlineData("update", "downgrade")]
    [InlineData("noop", "disable")]
    public async Task Stale_owner_after_cookie_authentication_cannot_read_or_write(string target, string fault)
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var fixture = await Fixture.CreateAsync();
        using var owner = await fixture.LoginAsync();
        fixture.AfterAuthentication = () => fixture.ApplyFaultAsync(fault);
        using var response = await fixture.CallAsync(owner, target);
        Assert.True(fixture.FenceHookHit);
        await fixture.AssertForbiddenUnchangedAsync(response);
    }

    [Theory]
    [InlineData("list", "FROM [rac].[BrokerAccountMetadata]")]
    [InlineData("create", "INSERT INTO [rac].[BrokerAccountMetadata]")]
    [InlineData("update", "UPDATE [rac].[BrokerAccountMetadata]")]
    [InlineData("noop", "FROM [rac].[BrokerAccountMetadata]")]
    public async Task Owner_expiring_during_metadata_operation_cannot_publish_or_commit(string target, string match)
    {
        if (!OperatingSystem.IsWindows()) return;
        var delay = new DelayAtCommand();
        await using var fixture = await Fixture.CreateAsync(delay);
        using var owner = await fixture.LoginAsync();
        await fixture.ExpireSoonAsync();
        delay.Match = match;
        using var response = await fixture.CallAsync(owner, target);
        Assert.True(delay.Hit);
        await fixture.AssertForbiddenUnchangedAsync(response);
    }
}
