using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;

namespace RAC.Api.Security;

internal static partial class RacBrainDepartmentGraphEndpoints
{
    private const string NominationPath="/api/admin/brain/lesson-reference-nomination";
    private const int NominationMaxRawTarget=275;
    private static readonly Regex NominationTarget=new(
        @"\A/api/admin/brain/lesson-reference-nomination\?decisionId=([a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12})&packetDigest=([A-F0-9]{64})(?:&sourceMetadataSha256=([A-F0-9]{64}))?\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    private static async Task<IResult> NominationAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>NominationMaxRawTarget||http.Request.ContentLength>0||
            http.Request.Headers.TransferEncoding.Count>0||http.Request.Headers.ContentEncoding.Count>0)
            return Results.BadRequest();
        var match=NominationTarget.Match(raw);
        var capture=HttpMethods.IsPost(http.Request.Method);
        if(!match.Success||!Guid.TryParseExact(match.Groups[1].Value,"D",out var decisionId)||decisionId==Guid.Empty||
            capture!=match.Groups[3].Success)return Results.BadRequest();
        if(capture)
        {
            var csrf=http.Request.Headers[RacAuthentication.CsrfHeader];
            if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        try
        {
            var result=capture
                ? await RacBrainLessonReferenceNominationAccess.NominateAsync(factory,http.User,decisionId,
                    match.Groups[2].Value,match.Groups[3].Value,ct)
                : await RacBrainLessonReferenceNominationAccess.InspectAsync(factory,http.User,decisionId,
                    match.Groups[2].Value,ct);
            if(result is null)return Results.StatusCode(StatusCodes.Status409Conflict);
            return Results.Ok(new
            {
                status=result.Status,sourceMetadataSha256=result.SourceMetadataSha256,
                nominatedUtc=result.NominatedUtc,nominationChanged=result.NominationChanged,
                sourceContentVerified=false,lessonValidated=false,sharingAuthorized=false,
                executionAuthorized=false,tradingAuthorized=false
            });
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(ArgumentException){return Results.BadRequest();}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException)&&!ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }
}
