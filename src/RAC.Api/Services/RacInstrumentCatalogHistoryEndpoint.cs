using System.Globalization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Api.Security;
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
        if (RacAnaChecklistSessionVerifier.ExactOwner(http.User) is null)
            return Results.Unauthorized();
        if (!TryQuery(http, out var asOf, out var watermark))
            return Results.BadRequest();
        try
        {
            var summary = await new RacInstrumentCatalogReviewQuery(factory).ReadAsync(asOf, watermark, ct);
            // The protected ticket was authenticated at request entry. Before
            // publishing asynchronously read metadata, verify the very same
            // owner/session/password version again using existing read access.
            // No lock spans the catalogue query; the verifier's short transaction
            // binds user and session atomically and rechecks expiry after commit.
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(TimeSpan.FromSeconds(5));
            var current = await new RacAnaChecklistSessionVerifier(factory).IsCurrentAsync(http.User, budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            return current ? Results.Ok(summary) : Results.Unauthorized();
        }
        catch (RacInstrumentCatalogReviewQuery.InvalidQueryException)
        {
            return Results.BadRequest();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // The local verification budget expired: suppress the summary.
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        catch (Exception ex) when (ex is SqlException or InvalidDataException or InvalidOperationException or TimeoutException or DbUpdateException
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
}
