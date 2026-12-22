using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Api.Security;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api.Services;

/// <summary>
/// Administrator-only global metadata history, no accounts, external data collection,
/// mutation or change of archive rights.
/// </summary>
public static class RacInstrumentCatalogHistoryEndpoint
{
    private const string Path = "/api/admin/instrument-catalog/history";
    private static readonly string[] UtcFormats =
        ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'"];

    public static IEndpointRouteBuilder MapRacInstrumentCatalogHistoryEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapGet(Path, GetAsync).RequireAuthorization("RacWalletOwner");
        return app;
    }

    private static async Task<IResult> GetAsync(HttpContext http,
        IDbContextFactory<RacDbContext> factory, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!IsAuthenticatedAdministrator(http.User))
            return Results.Unauthorized();
        if (!TryQuery(http, out var asOf, out var watermark))
            return Results.BadRequest();
        try
        {
            return Results.Ok(await new RacInstrumentCatalogReviewQuery(factory).ReadAsync(asOf, watermark, ct));
        }
        catch (RacInstrumentCatalogReviewQuery.InvalidQueryException)
        {
            return Results.BadRequest();
        }
        catch (Exception ex) when (ex is SqlException or InvalidDataException or InvalidOperationException
            or ArgumentException or OverflowException)
        {
            // Unavailable schema/permissions or invalid archive: never reveal
            // connection, schema, exception details or use another source.
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static bool TryQuery(HttpContext http, out DateTimeOffset? asOf, out long? watermark)
    {
        asOf = null;
        watermark = null;
        var request = http.Request;
        if (!HttpMethods.IsGet(request.Method) || request.ContentLength > 0 ||
            request.Headers.ContainsKey("Transfer-Encoding"))
            return false;
        string? target = http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if (string.Equals(target, Path, StringComparison.Ordinal) && !request.QueryString.HasValue)
            return true;
        if (target is null || !target.StartsWith(Path + "?", StringComparison.Ordinal) ||
            request.QueryString.Value is not { Length: > 1 and <= 160 })
            return false;

        var query = request.Query;
        if (query.Count != 2 ||
            !query.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(["asOf", "watermark"]) ||
            query["asOf"].Count != 1 || query["watermark"].Count != 1)
            return false;
        var rawDate = query["asOf"][0];
        var rawWatermark = query["watermark"][0];
        if (!DateTimeOffset.TryParseExact(rawDate, UtcFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsedDate) ||
            !long.TryParse(rawWatermark, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedWatermark) ||
            parsedWatermark < 0 || parsedWatermark.ToString(CultureInfo.InvariantCulture) != rawWatermark)
            return false;
        var now = DateTimeOffset.UtcNow;
        if (parsedDate > now || parsedDate < now.AddDays(-RacInstrumentCatalogReviewQuery.MaximumHistoryDays))
            return false;
        asOf = parsedDate.ToUniversalTime();
        watermark = parsedWatermark;
        return true;
    }

    private static bool IsAuthenticatedAdministrator(ClaimsPrincipal principal)
    {
        var identities = principal.Identities.Where(x => x.IsAuthenticated).ToArray();
        if (identities.Length != 1 || identities[0].AuthenticationType != RacAuthentication.Scheme)
            return false;
        var identifiers = identities[0].FindAll(ClaimTypes.NameIdentifier).ToArray();
        var roles = identities[0].FindAll(ClaimTypes.Role).ToArray();
        return identifiers.Length == 1 && roles.Length == 1 && roles[0].Value == RacRoles.Administrator &&
            Guid.TryParseExact(identifiers[0].Value, "D", out var id) && id != Guid.Empty;
    }
}
