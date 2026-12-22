using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using RAC.Api.Security;

namespace RAC.Tests;

public sealed class RacCsrfHttpTests
{
    [Fact]
    public async Task Unsafe_methods_require_exactly_one_csrf_header_and_safe_methods_do_not()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRacAuthentication(true);
        await using var app = builder.Build();
        app.UseRacSecurity();
        string[] safe = ["GET", "HEAD", "OPTIONS"];
        string[] unsafeMethods = ["POST", "DELETE", "PUT", "PATCH", "PURGE"];
        var reached = 0;
        app.MapMethods("/synthetic/csrf", [.. safe, .. unsafeMethods], () =>
        {
            Interlocked.Increment(ref reached);
            return Results.NoContent();
        }).AllowAnonymous();
        await app.StartAsync();
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            async Task<HttpStatusCode> Send(string method, params string[] header)
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), "/synthetic/csrf");
                if (header.Length > 0)
                    Assert.True(request.Headers.TryAddWithoutValidation(RacAuthentication.CsrfHeader, header));
                using var response = await http.SendAsync(request);
                return response.StatusCode;
            }
            foreach (var method in safe)
                Assert.Equal(HttpStatusCode.NoContent, await Send(method));
            foreach (var method in unsafeMethods)
            {
                Assert.Equal(HttpStatusCode.Forbidden, await Send(method));
                Assert.Equal(HttpStatusCode.Forbidden, await Send(method, "0"));
                Assert.Equal(HttpStatusCode.Forbidden, await Send(method, "1", "1"));
                Assert.Equal(HttpStatusCode.Forbidden, await Send(method, "1,1"));
                Assert.Equal(HttpStatusCode.NoContent, await Send(method, "1"));
            }
            Assert.Equal(safe.Length + unsafeMethods.Length, reached);
        }
        finally { await app.StopAsync(); }
    }
}
