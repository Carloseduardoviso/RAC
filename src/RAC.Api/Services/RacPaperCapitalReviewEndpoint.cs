using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api.Services;

/// <summary>Owner-only read-only PAPER summary. No request parameters or external evidence accepted.</summary>
public static class RacPaperCapitalReviewEndpoint
{
    private const string Path = "/api/admin/paper/capital-review";

    public static IEndpointRouteBuilder MapRacPaperCapitalReviewEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapGet(Path, GetAsync).RequireAuthorization("RacWalletOwner");
        return app;
    }

    private static async Task<IResult> GetAsync(HttpContext http,
        IDbContextFactory<RacDbContext> factory, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!TryAuthenticatedOwner(http.User, out var ownerId))
            return Results.Unauthorized();

        // No aliases, query-driven account selection, body or caller policy input.
        if (!HttpMethods.IsGet(http.Request.Method) || http.Request.QueryString.HasValue ||
            http.Request.ContentLength > 0 || http.Request.Headers.ContainsKey("Transfer-Encoding") ||
            !string.Equals(http.Features.Get<IHttpRequestFeature>()?.RawTarget, Path, StringComparison.Ordinal))
            return Results.BadRequest();
        try
        {
            var summary = await new RacPaperCapitalReviewQuery(factory).ReadAsync(ownerId, ct);
            return summary is null ? Results.StatusCode(StatusCodes.Status403Forbidden) : Results.Ok(summary);
        }
        catch (Exception ex) when (ex is SqlException or DbUpdateException or InvalidOperationException
            or ArgumentException or OverflowException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static bool TryAuthenticatedOwner(ClaimsPrincipal principal, out Guid ownerId)
    {
        ownerId = Guid.Empty;
        var authenticated = principal.Identities.Where(i => i.IsAuthenticated).ToArray();
        if (authenticated.Length != 1 || authenticated[0].AuthenticationType != RacAuthentication.Scheme)
            return false;
        var identifiers = authenticated[0].FindAll(ClaimTypes.NameIdentifier).ToArray();
        var roles = authenticated[0].FindAll(ClaimTypes.Role).ToArray();
        // Existing RAC authentication validates the signed cookie against the
        // enabled user and active persisted session; never trust request-supplied identity.
        return identifiers.Length == 1 && roles.Length == 1 && roles[0].Value == RacRoles.Administrator &&
            Guid.TryParseExact(identifiers[0].Value, "D", out ownerId) && ownerId != Guid.Empty;
    }
}
