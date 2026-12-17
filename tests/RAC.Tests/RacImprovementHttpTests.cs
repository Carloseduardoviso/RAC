using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api;
using RAC.Api.Security;
using RAC.Domain;

namespace RAC.Tests;

public sealed class RacImprovementHttpTests
{
    [Fact]
    public async Task Dashboard_enforces_http_roles_and_fails_closed()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRacAuthentication(true);
        // Synthetic principals only; production cookie/database validation is unchanged.
        builder.Services.PostConfigure<CookieAuthenticationOptions>(RacAuthentication.Scheme,
            options => options.Events.OnValidatePrincipal = _ => Task.CompletedTask);
        await using var app = builder.Build();
        app.UseRacSecurity();
        app.MapRacImprovements(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        await app.StartAsync();
        try
        {
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                { BaseAddress = new Uri(app.Urls.Single()) };
            const string path = "/api/improvements/dashboard";
            using var anonymous = await http.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            var options = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(RacAuthentication.Scheme);
            foreach (var (role, expected) in new[] {
                (RacRoles.Operator, HttpStatusCode.Forbidden),
                (RacRoles.Administrator, HttpStatusCode.ServiceUnavailable),
                (RacRoles.RiskReviewer, HttpStatusCode.ServiceUnavailable) })
            {
                var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, role),
                    new Claim(ClaimTypes.Name, "synthetic-test") }, RacAuthentication.Scheme);
                var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity),
                    new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(5) },
                    RacAuthentication.Scheme);
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                request.Headers.Add("Cookie", "RAC.Session=" + options.TicketDataFormat.Protect(ticket));
                using var response = await http.SendAsync(request);
                Assert.Equal(expected, response.StatusCode);
                if (expected == HttpStatusCode.ServiceUnavailable)
                    Assert.True(response.Headers.CacheControl?.NoStore);
            }
        }
        finally { await app.StopAsync(); }
    }
}
