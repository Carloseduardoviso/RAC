using System.Data;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Api.Security;

internal static partial class RacUniversityCurriculumEndpoints
{
    private const string RetrainingPath="/api/admin/university/retraining";
    private static readonly Regex CanonicalRetrainingTarget=new(
        @"\A/api/admin/university/retraining\?memberId=([a-z0-9][a-z0-9_-]{0,79})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    private static async Task<IResult> ReadRetrainingAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>160||http.Request.Path.Value!=RetrainingPath||http.Request.ContentLength>0||
            http.Request.Headers.TransferEncoding.Count>0||http.Request.Headers.ContentEncoding.Count>0)
            return Results.BadRequest();
        var match=CanonicalRetrainingTarget.Match(raw);
        if(!match.Success)return Results.BadRequest();
        try
        {
            var bytes=await ReadRetrainingProjectionAsync(factory,http.User,match.Groups[1].Value,ct);
            return Results.Bytes(bytes,"application/json; charset=utf-8");
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException or ArgumentException or JsonException or FormatException)&&
            !ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }

    private static async Task<byte[]> ReadRetrainingProjectionAsync(IDbContextFactory<RacDbContext> factory,
        ClaimsPrincipal principal,string memberId,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (ownerId,sessionId)=RequireOwnerPrincipal(principal);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
        var applied=await db.Database.GetAppliedMigrationsAsync(ct);
        if(!applied.Contains(RegistryMigration,StringComparer.Ordinal)||!applied.Contains(AssessmentMigration,StringComparer.Ordinal))
            throw new InvalidOperationException("Training assessment schema unavailable.");
        var curriculum=await ReadCurrentCurriculumAsync(db,memberId,ct);var plan=curriculum.Plan;
        var observations=new List<RacOrganizationTrainingPolicy.Observation>();
        var counts=await ReadPracticeCountsWithinTransactionAsync(db,plan,ct,observations);
        var assessment=RacUniversityRetrainingReview.Evaluate(plan,observations,DateTimeOffset.UtcNow);
        // Allowlist only. No individual time, hash, identity, evidence, or even
        // private source identifiers. Counts describe declarations, not reality.
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new
        {
            memberId=plan.MemberId,planId=plan.PlanId,status=assessment.Status,
            reviewHorizonDays=RacUniversityRetrainingReview.ReviewHorizonDays,
            declarationCount=counts.DeclarationCount,declarationIntegrityVerified=counts.DeclarationCount>0,
            knownSyntheticArtifactDeclared=assessment.KnownSyntheticArtifactDeclared,
            modules=assessment.Modules.Select(x=>new
            {
                moduleId=x.ModuleId,status=x.Status,recentPassedCount=x.RecentPassedCount,
                recentFailedCount=x.RecentFailedCount,stalePassedCount=x.StalePassedCount,
                staleFailedCount=x.StaleFailedCount,reusedDigestObservationCount=x.ReusedDigestObservationCount
            }).ToArray(),
            practiceVerified=assessment.PracticeVerified,independentReviewVerified=assessment.IndependentReviewVerified,
            certificationAuthorized=assessment.CertificationAuthorized,careerAuthorized=assessment.CareerAuthorized,
            activationAuthorized=assessment.ActivationAuthorized,tradingAuthorized=assessment.TradingAuthorized
        });
        if(bytes.Length>8192)throw new InvalidOperationException("Retraining report exceeds capacity.");
        await RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();await tx.CommitAsync(ct);
        return bytes;
    }
}
