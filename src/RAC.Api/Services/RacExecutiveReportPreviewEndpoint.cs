using RAC.Application;

namespace RAC.Api.Services;

/// <summary>Read-only fictional preview and ZIP selection under the existing owner policy.</summary>
public static class RacExecutiveReportPreviewEndpoint
{
    private const string Path="/api/admin/executive-report-preview";

    public static IEndpointRouteBuilder MapRacExecutiveReportPreviewEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapGet(Path, Get).RequireAuthorization("RacWalletOwner");
        return app;
    }

    private static IResult Get(HttpContext http)
    {
        http.Response.Headers.CacheControl="no-store";
        if(http.Request.Path.Value!=Path||http.Request.ContentLength is >0||
            http.Request.Headers.ContainsKey("Transfer-Encoding"))return Results.BadRequest();
        RacExecutiveReportPreviewRequest request;
        try{request=RacExecutiveReportPreviewRequest.Parse(http.Request.QueryString.Value);}
        catch(ArgumentException){return Results.BadRequest();}
        var result=RacSyntheticExecutiveReportDemo.Preview(request.Selection);
        if(request.Download)
            return result.Package.Zip is byte[] zip
                ?Results.File(zip,"application/zip","rac-executive-preview.zip")
                :Results.StatusCode(StatusCodes.Status422UnprocessableEntity);
        return Results.Json(new
        {
            frequency=result.Calendar.Frequency.ToString(),
            windows=result.Calendar.Windows,
            categories=result.Categories.Select(x=>x.ToString()),
            missingPeriods=result.MissingPeriods,
            metrics=result.Metrics,
            packageAvailable=result.Package.Zip is not null,
            packageSha256=result.Package.PackageSha256,
            packageVerifiedAtBuild=result.Package.VerifiedAtBuild,
            status=result.Package.Status,
            preferencesPersisted=false,scheduleCreated=false,notificationsAuthorized=false,
            reportDelivered=false,tradingAuthorized=false
        });
    }
}
