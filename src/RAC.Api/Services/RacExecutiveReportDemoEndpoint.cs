using RAC.Application;

namespace RAC.Api.Services;

/// <summary>Fixed fictional report package; reuses the existing owner-only policy.
/// No database access, configurable input, financial operation or external provider.</summary>
public static class RacExecutiveReportDemoEndpoint
{
    private const string Path = "/api/admin/executive-report-demo";

    public static IEndpointRouteBuilder MapRacExecutiveReportDemoEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapGet(Path, Get).RequireAuthorization("RacWalletOwner");
        return app;
    }

    private static IResult Get(HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (http.Request.QueryString.HasValue || http.Request.ContentLength > 0)
            return Results.BadRequest();
        var result = RacSyntheticExecutiveReportDemo.Build();
        return result.Zip is null
            ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            : Results.File(result.Zip, "application/zip", "rac-executive-demo.zip");
    }
}