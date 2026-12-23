using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;

namespace RAC.Api.Security;

// Owner-only diagnostic of whether persisted knowledge prerequisites exist.
// Never grants a scope, returns evidence content or submits a retrieval.
internal static partial class RacBrainDepartmentGraphEndpoints
{
    private const string KnowledgePreflightPath="/api/admin/brain/knowledge-preflight";
    private static readonly Regex CanonicalKnowledgePreflightTarget=new(
        @"\A/api/admin/brain/knowledge-preflight\?memoryId=([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    private static async Task<IResult> ReadKnowledgePreflightAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>MaxRawTargetLength||http.Request.Path.Value!=KnowledgePreflightPath||
            http.Request.ContentLength>0||http.Request.Headers.TransferEncoding.Count>0||
            http.Request.Headers.ContentEncoding.Count>0)
            return Results.BadRequest();
        var match=CanonicalKnowledgePreflightTarget.Match(raw);
        if(!match.Success||!Guid.TryParseExact(match.Groups[1].Value,"D",out var memoryId)||memoryId==Guid.Empty)
            return Results.BadRequest();
        try
        {
            var result=await RacBrainOwnerGraphAccess.ReadKnowledgePreflightAsync(factory,http.User,memoryId,ct);
            return Results.Ok(new
            {
                status="RETRIEVAL_BLOCKED",sourceKind=result.SourceKind,recordedReviewState=result.RecordedReviewState,
                licenseMetadataState=result.LicenseMetadataState,blockers=result.Blockers,
                scopeVerified=false,licenseVerified=false,reviewerIdentityVerified=false,
                canPersistEmbedding=false,canRetrieve=false,tradingAuthorized=false
            });
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException) && !ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }
}
