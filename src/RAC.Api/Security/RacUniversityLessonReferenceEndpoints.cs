using System.Data;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;

namespace RAC.Api.Security;

internal static partial class RacUniversityCurriculumEndpoints
{
    private const string LessonReferencePath="/api/admin/university/lesson-reference";
    private const string LessonProvenanceModule="COLLECTIVE_MEMORY_PROVENANCE";
    private static readonly Regex LessonReferenceTarget=new(
        @"\A/api/admin/university/lesson-reference\?memberId=([a-z0-9][a-z0-9_-]{0,79})&moduleId=([A-Z][A-Z0-9_]{0,79})&decisionId=([a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12})&packetDigest=([A-F0-9]{64})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    private static async Task<IResult> ReadLessonReferenceAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>320||!string.Equals(http.Request.Path.Value,LessonReferencePath,StringComparison.Ordinal)||
            http.Request.ContentLength>0||http.Request.Headers.TransferEncoding.Count>0||
            http.Request.Headers.ContentEncoding.Count>0)return Results.BadRequest();
        var match=LessonReferenceTarget.Match(raw);
        if(!match.Success||!Guid.TryParseExact(match.Groups[3].Value,"D",out var decisionId)||decisionId==Guid.Empty)
            return Results.BadRequest();
        var memberId=match.Groups[1].Value;
        var moduleId=match.Groups[2].Value;
        var packetDigest=match.Groups[4].Value;
        try
        {
            var (ownerId,sessionId)=RequireOwnerPrincipal(http.User);
            await using var db=await factory.CreateDbContextAsync(ct);
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            await RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
            var applied=await db.Database.GetAppliedMigrationsAsync(ct);
            if(!applied.Contains(RegistryMigration,StringComparer.Ordinal))
                throw new InvalidOperationException("Organization registry unavailable.");
            var curriculum=await ReadCurrentCurriculumAsync(db,memberId,ct);
            if(moduleId!=LessonProvenanceModule||!curriculum.Plan.RequiredModules.Contains(moduleId,StringComparer.Ordinal))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if(!await RacBrainLessonReferenceNominationAccess.InspectCurrentNominationAsync(db,http.User,decisionId,packetDigest,ct))
                return Results.Conflict();
            await RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
            ct.ThrowIfCancellationRequested();
            await tx.CommitAsync(ct);
            // Current reference metadata only, not content or authority.
            return Results.Ok(new
            {
                activationAuthorized=false,certificationAuthorized=false,independentReviewVerified=false,
                lessonValidated=false,memberId=curriculum.Plan.MemberId,moduleId,planId=curriculum.Plan.PlanId,
                practiceVerified=false,referenceNominationVerified=true,sharingAuthorized=false,
                sourceContentVerified=false,status="REFERENCE_CANDIDATE_REVIEW_REQUIRED",tradingAuthorized=false
            });
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when ((ex is SqlException or TimeoutException or InvalidOperationException)&&!ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }
}