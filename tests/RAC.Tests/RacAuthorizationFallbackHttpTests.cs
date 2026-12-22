using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RAC.Api.Security;
using RAC.Domain;

namespace RAC.Tests;

public sealed class RacAuthorizationFallbackHttpTests
{
    [Fact]
    public async Task Unclassified_routes_are_denied_even_for_authenticated_admins()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRacAuthentication(true);
        // Test-only principals: this suite targets routing policies, not database session validation.
        builder.Services.PostConfigure<CookieAuthenticationOptions>(RacAuthentication.Scheme,
            options => options.Events.OnValidatePrincipal = _ => Task.CompletedTask);
        await using var app = builder.Build();
        app.UseRacSecurity();
        app.MapGet("/synthetic/unclassified", () => "secret");
        app.MapGet("/synthetic/public", () => "ok").AllowAnonymous();
        app.MapGet("/synthetic/private", () => "ok").RequireAuthorization();
        app.MapGet("/synthetic/admin", () => "ok").RequireAuthorization("RacWalletOwner");
        await app.StartAsync();
        try
        {
            var options = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(RacAuthentication.Scheme);
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
                { BaseAddress = new Uri(app.Urls.Single()) };

            async Task<HttpStatusCode> Send(string path, string? role = null, HttpMethod? method = null)
            {
                using var request = new HttpRequestMessage(method ?? HttpMethod.Get, path);
                if (role is not null)
                {
                    var identity = new ClaimsIdentity(
                        [new Claim(ClaimTypes.Name, "synthetic"), new Claim(ClaimTypes.Role, role)],
                        RacAuthentication.Scheme);
                    var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity),
                        new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(5) },
                        RacAuthentication.Scheme);
                    request.Headers.Add("Cookie", "RAC.Session=" + options.TicketDataFormat.Protect(ticket));
                }
                using var response = await http.SendAsync(request);
                return response.StatusCode;
            }

            Assert.Equal(HttpStatusCode.Unauthorized, await Send("/synthetic/unclassified"));
            Assert.Equal(HttpStatusCode.Forbidden, await Send("/synthetic/unclassified", RacRoles.Viewer));
            Assert.Equal(HttpStatusCode.Forbidden, await Send("/synthetic/unclassified", RacRoles.Administrator));
            Assert.Equal(HttpStatusCode.OK, await Send("/synthetic/public"));
            Assert.Equal(HttpStatusCode.Unauthorized, await Send("/synthetic/private"));
            Assert.Equal(HttpStatusCode.OK, await Send("/synthetic/private", RacRoles.Viewer));
            Assert.Equal(HttpStatusCode.Forbidden, await Send("/synthetic/admin", RacRoles.Viewer));
            Assert.Equal(HttpStatusCode.OK, await Send("/synthetic/admin", RacRoles.Administrator));
            Assert.Equal(HttpStatusCode.NotFound, await Send("/synthetic/not-found"));
            Assert.Equal(HttpStatusCode.Unauthorized, await Send("/synthetic/admin", method: HttpMethod.Post));
            Assert.Equal(HttpStatusCode.Forbidden, await Send("/synthetic/admin", RacRoles.Administrator, HttpMethod.Post));
        }
        finally { await app.StopAsync(); }
    }
}