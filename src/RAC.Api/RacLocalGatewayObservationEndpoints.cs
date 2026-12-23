using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Primitives;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api;

/// <summary>Explicit opt-in, owner-only local diagnostic. No model call, external
/// exporter, persistence, operational configuration change or anonymous scrape.</summary>
public static class RacLocalGatewayObservationEndpoints
{
    internal const string Flag = "Specialists:AnaAdvisory:LocalGatewayObservationEnabled";
    private const string Path = "/api/ana/local-gateway/diagnostic-metrics";
    private const string SummaryPath = "/api/ana/local-gateway/diagnostic-summary";

    private static bool Enabled(IConfiguration configuration) =>
        string.Equals(configuration[Flag], "true", StringComparison.OrdinalIgnoreCase);

    public static void AddRacLocalGatewayObservation(IServiceCollection services, IConfiguration configuration)
    {
        var startup = configuration.GetReloadToken();
        if (!Enabled(configuration) || startup.HasChanged) return;
        services.TryAddSingleton(_ => new Runtime(configuration, startup));
        services.AddHostedService<Runtime>(sp => sp.GetRequiredService<Runtime>());
    }

    public static void MapRacLocalGatewayObservation(IEndpointRouteBuilder app)
    {
        app.MapGet(Path, Read).RequireAuthorization("RacWalletOwner");
        app.MapGet(SummaryPath, ReadSummary).RequireAuthorization("RacWalletOwner");
    }

    private static bool IsExactOwner(HttpContext http)
    {
        var identities = http.User.Identities.Where(i => i.IsAuthenticated).ToArray();
        if (identities.Length != 1 || identities[0].AuthenticationType != RacAuthentication.Scheme)
            return false;
        var ids = identities[0].FindAll(ClaimTypes.NameIdentifier).ToArray();
        var roles = identities[0].FindAll(ClaimTypes.Role).ToArray();
        return ids.Length == 1 && Guid.TryParseExact(ids[0].Value, "D", out var owner) &&
            owner != Guid.Empty && roles.Length == 1 && roles[0].Value == RacRoles.Administrator;
    }

    private static IResult? ValidateRequest(HttpContext http, string path)
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        if (!IsExactOwner(http)) return Results.Unauthorized();
        var csrf = http.Request.Headers[RacAuthentication.CsrfHeader];
        if (csrf.Count != 1 || csrf[0] != "1") return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (http.Request.QueryString.HasValue ||
            !string.Equals(http.Features.Get<IHttpRequestFeature>()?.RawTarget, path, StringComparison.Ordinal) ||
            http.Request.ContentLength is > 0 ||
            http.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true)
            return Results.BadRequest(new { error = "Invalid local diagnostic request." });
        return null;
    }

    private static IResult Read(HttpContext http)
    {
        var rejected = ValidateRequest(http, Path);
        if (rejected is not null) return rejected;

        var runtime = http.RequestServices.GetService<Runtime>();
        var text = runtime?.ReadText();
        if (!IsExactOwner(http)) return Results.Unauthorized();
        if (text is null || runtime is null || !runtime.CanRead())
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        return Results.Text(text, "text/plain; version=0.0.4; charset=utf-8", Encoding.UTF8);
    }

    private static IResult ReadSummary(HttpContext http)
    {
        var rejected = ValidateRequest(http, SummaryPath);
        if (rejected is not null) return rejected;
        var runtime = http.RequestServices.GetService<Runtime>();
        var summary = runtime?.ReadSummary();
        if (!IsExactOwner(http)) return Results.Unauthorized();
        if (summary is null || runtime is null || !runtime.CanRead())
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        return Results.Json(summary, statusCode: summary.ReportedMeterMeasurements is null
            ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status200OK);
    }

    private sealed class Runtime(IConfiguration configuration, IChangeToken startup) : IHostedService, IDisposable
    {
        private readonly object sync = new();
        private RacLocalGatewayDiagnosticObservation? observer;
        private IDisposable? subscription;
        private bool revoked, started;

        public Task StartAsync(CancellationToken cancellationToken)
        {
            lock (sync)
            {
                if (started || revoked) return Task.CompletedTask;
                started = true;
                if (startup.HasChanged || !Enabled(configuration) || cancellationToken.IsCancellationRequested)
                {
                    revoked = true;
                    return Task.CompletedTask;
                }
                observer = new();
            }
            // Register outside the lock: a previously changed token may invoke the
            // callback synchronously. Never dispose this subscription in its callback.
            IDisposable? registration = startup.RegisterChangeCallback(_ => Revoke(), null);
            lock (sync)
            {
                if (!revoked)
                {
                    subscription = registration;
                    registration = null;
                }
            }
            registration?.Dispose();
            if (startup.HasChanged || !Enabled(configuration)) Revoke();
            return Task.CompletedTask;
        }

        public bool CanRead()
        {
            if (startup.HasChanged || !Enabled(configuration)) Revoke();
            lock (sync) return !revoked && observer is not null;
        }

        public string? ReadText()
        {
            if (!CanRead()) return null;
            string? result;
            lock (sync) result = revoked ? null : observer?.ReadPrometheusText();
            return CanRead() ? result : null;
        }

        public RacLocalGatewayDiagnosticObservation.Summary? ReadSummary()
        {
            if (!CanRead()) return null;
            RacLocalGatewayDiagnosticObservation.Summary? result;
            lock (sync) result = revoked ? null : observer?.ReadSummary();
            return CanRead() ? result : null;
        }

        private void Revoke()
        {
            RacLocalGatewayDiagnosticObservation? expired;
            lock (sync)
            {
                revoked = true;
                expired = observer;
                observer = null;
            }
            expired?.Dispose();
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            Dispose();
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            Revoke();
            IDisposable? registration;
            lock (sync)
            {
                registration = subscription;
                subscription = null;
            }
            registration?.Dispose();
        }
    }
}
