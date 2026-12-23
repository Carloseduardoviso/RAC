using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RAC.Api;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

// Uses the existing serial meter collection, so each synthetic host owns its
// measurement window and cannot accidentally observe a different test's calls.
[Collection("Stage13GatewayObservation")]
public sealed partial class RacLocalGatewayObservationHttpTests
{
    private const string Path = "/api/ana/local-gateway/diagnostic-metrics";
    private const string Enabled = "Specialists:AnaAdvisory:LocalGatewayObservationEnabled";
    private const string Owner = "11111111-2222-3333-4444-555555555555";

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("yes")]
    public async Task DisabledAtStartCannotBeginCollectingLater(string? configured)
    {
        await using var fixture = await HostFixture.StartAsync(configured);
        using var owner = fixture.Client(RacRoles.Administrator);
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.Zero, 2, 1);
        using (var denied = await owner.GetAsync(Path))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, denied.StatusCode);

        fixture.App.Configuration[Enabled] = "true";
        ((IConfigurationRoot)fixture.App.Configuration).Reload();
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.Zero, 7, 1);
        using var stillDenied = await owner.GetAsync(Path);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, stillDenied.StatusCode);
        Assert.True(stillDenied.Headers.CacheControl!.NoStore);
        Assert.DoesNotContain("rac_local_gateway_", await stillDenied.Content.ReadAsStringAsync());
        Assert.Equal(0, fixture.Database.Calls);
    }

    [Fact]
    public async Task OwnerReadsOnlyReconciledSnapshotWithoutRemoteOrDatabaseCalls()
    {
        await using var fixture = await HostFixture.StartAsync("true");
        using var owner = fixture.Client(RacRoles.Administrator);
        using (var empty = await owner.GetAsync(Path))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, empty.StatusCode);
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.FromMilliseconds(2.5), 7, 1);
        RacLocalGatewayMetrics.Record(false, "synthetic-private-marker", TimeSpan.Zero, null, null);
        using var first = await owner.GetAsync(Path);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True(first.Headers.CacheControl!.NoStore);
        Assert.Equal("text/plain", first.Content.Headers.ContentType!.MediaType);
        Assert.Equal("0.0.4", first.Content.Headers.ContentType.Parameters.Single(x => x.Name == "version").Value);
        Assert.Equal("nosniff", Assert.Single(first.Headers.GetValues("X-Content-Type-Options")));
        var body = await first.Content.ReadAsStringAsync();
        Assert.Contains("rac_local_gateway_attempts_total{protocol=\"checklist\",outcome=\"success\"} 1\n", body);
        Assert.Contains("rac_local_gateway_duration_milliseconds_sum{protocol=\"checklist\",outcome=\"success\"} 2.5\n", body);
        Assert.Contains("rac_local_gateway_input_tokens_total{protocol=\"checklist\",outcome=\"success\"} 7\n", body);
        Assert.Contains("rac_local_gateway_external_zero_samples_total", body);
        Assert.DoesNotContain(Owner, body);
        Assert.DoesNotContain("synthetic-private-marker", body);
        Assert.DoesNotContain("cost", body, StringComparison.OrdinalIgnoreCase);
        using var second = await owner.GetAsync(Path);
        Assert.Equal(body, await second.Content.ReadAsStringAsync());
        Assert.Equal(0, fixture.Database.Calls);
    }

    [Fact]
    public async Task AnonymousNonOwnerMalformedClaimsAndUnsafeRequestsCannotRead()
    {
        await using var fixture = await HostFixture.StartAsync("true");
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.Zero, 1, 1);
        using var anonymous = fixture.Client(null);
        using (var denied = await anonymous.GetAsync(Path))
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        foreach (var role in new[] { RacRoles.Operator, RacRoles.RiskReviewer })
        {
            using var other = fixture.Client(role);
            using var denied = await other.GetAsync(Path);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        using (var invalidOwner = fixture.Client(RacRoles.Administrator, "not-a-guid"))
        using (var denied = await invalidOwner.GetAsync(Path))
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using (var duplicateRole = fixture.Client(RacRoles.Administrator, duplicateRole: true))
        using (var denied = await duplicateRole.GetAsync(Path))
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        using var owner = fixture.Client(RacRoles.Administrator);
        owner.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
        using (var denied = await owner.GetAsync(Path))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        owner.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, new[] { "1", "1" });
        using (var denied = await owner.GetAsync(Path))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        owner.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
        owner.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
        using (var denied = await owner.GetAsync(Path + "?probe=1"))
            Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        using (var request = new HttpRequestMessage(HttpMethod.Get, Path)
        {
            Content = new StringContent("forbidden", Encoding.UTF8, "text/plain")
        })
        using (var denied = await owner.SendAsync(request))
            Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        using (var denied = await owner.PostAsync(Path, new StringContent("")))
            Assert.Contains(denied.StatusCode, new[] { HttpStatusCode.MethodNotAllowed, HttpStatusCode.Forbidden });
        Assert.Equal(0, fixture.Database.Calls);
    }

    [Fact]
    public async Task IncompleteAggregateCannotBeExported()
    {
        await using var fixture = await HostFixture.StartAsync("true");
        using var owner = fixture.Client(RacRoles.Administrator);
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.Zero, null, null);
        using var response = await owner.GetAsync(Path);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("rac_local_gateway_", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, fixture.Database.Calls);
    }

    [Fact]
    public async Task AnyReloadRevokesObservationEvenWhenFlagRemainsTrue()
    {
        await using var fixture = await HostFixture.StartAsync("true");
        using var owner = fixture.Client(RacRoles.Administrator);
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.Zero, 3, 1);
        using (var before = await owner.GetAsync(Path)) Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        ((IConfigurationRoot)fixture.App.Configuration).Reload();
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.Zero, 4, 1);
        using var after = await owner.GetAsync(Path);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, after.StatusCode);
        Assert.DoesNotContain("rac_local_gateway_", await after.Content.ReadAsStringAsync());
        Assert.Equal(0, fixture.Database.Calls);
    }

    [Fact]
    public async Task ExplicitDisableAndReenableRequireRestart()
    {
        await using var fixture = await HostFixture.StartAsync("true");
        using var owner = fixture.Client(RacRoles.Administrator);
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.Zero, 3, 1);
        using (var before = await owner.GetAsync(Path)) Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        fixture.App.Configuration[Enabled] = "false";
        using (var disabled = await owner.GetAsync(Path))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, disabled.StatusCode);
        fixture.App.Configuration[Enabled] = "true";
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.Zero, 4, 1);
        using var denied = await owner.GetAsync(Path);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, denied.StatusCode);
        Assert.Equal(0, fixture.Database.Calls);
    }

    private sealed class HostFixture(WebApplication app, NeverDbFactory database) : IAsyncDisposable
    {
        public WebApplication App { get; } = app;
        public NeverDbFactory Database { get; } = database;

        public static async Task<HostFixture> StartAsync(string? enabled)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [Enabled] = enabled });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            var database = new NeverDbFactory();
            builder.Services.AddSingleton<IDbContextFactory<RacDbContext>>(database);
            builder.Services.AddRacAuthentication(true);
            // Only the ticket is synthetic. Production owner policy and security middleware are unchanged.
            builder.Services.PostConfigure<CookieAuthenticationOptions>(RacAuthentication.Scheme,
                options => options.Events.OnValidatePrincipal = _ => Task.CompletedTask);
            RacLocalGatewayObservationEndpoints.AddRacLocalGatewayObservation(builder.Services, builder.Configuration);
            var app = builder.Build();
            app.UseRacSecurity();
            RacLocalGatewayObservationEndpoints.MapRacLocalGatewayObservation(app);
            await app.StartAsync();
            return new(app, database);
        }

        public HttpClient Client(string? role, string? id = null, bool duplicateRole = false)
        {
            var client = new HttpClient { BaseAddress = new Uri(App.Urls.Single()) };
            client.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
            if (role is not null)
            {
                var options = App.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                    .Get(RacAuthentication.Scheme);
                var claims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, id ?? Owner),
                    new(ClaimTypes.Role, role)
                };
                if (duplicateRole) claims.Add(new(ClaimTypes.Role, role));
                var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, RacAuthentication.Scheme));
                var ticket = new AuthenticationTicket(principal, RacAuthentication.Scheme);
                client.DefaultRequestHeaders.TryAddWithoutValidation("Cookie",
                    options.Cookie.Name + "=" + options.TicketDataFormat.Protect(ticket));
            }
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            await App.StopAsync();
            await App.DisposeAsync();
        }
    }

    private sealed class NeverDbFactory : IDbContextFactory<RacDbContext>
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public RacDbContext CreateDbContext()
        {
            Interlocked.Increment(ref calls);
            throw new InvalidOperationException("Synthetic observation endpoint must not access SQL.");
        }
    }
}
