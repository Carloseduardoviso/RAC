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
    private const string CompetencyGapPath="/api/admin/university/competency-gap";
    private static readonly Regex CanonicalCompetencyGapTarget=new(
        @"\A/api/admin/university/competency-gap\?memberId=([a-z0-9][a-z0-9_-]{0,79})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    private static async Task<IResult> ReadCompetencyGapAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>160||http.Request.Path.Value!=CompetencyGapPath||http.Request.ContentLength>0||
            http.Request.Headers.TransferEncoding.Count>0||http.Request.Headers.ContentEncoding.Count>0)
            return Results.BadRequest();
        var match=CanonicalCompetencyGapTarget.Match(raw);
        if(!match.Success)return Results.BadRequest();
        try
        {
            var bytes=await ReadCompetencyGapProjectionAsync(factory,http.User,match.Groups[1].Value,ct);
            return Results.Bytes(bytes,"application/json; charset=utf-8");
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException or ArgumentException or JsonException)&&
            !ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }

    private static async Task<byte[]> ReadCompetencyGapProjectionAsync(IDbContextFactory<RacDbContext> factory,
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
        var curriculum=await ReadCurrentCurriculumAsync(db,memberId,ct);
        var plan=curriculum.Plan;
        var counts=await ReadPracticeCountsWithinTransactionAsync(db,plan,ct);
        var catalog=RacCompetencyTrainingReview.DescribeCurriculum(plan);
        if(!catalog.Select(x=>x.ModuleId).SequenceEqual(plan.RequiredModules,StringComparer.Ordinal)||
            catalog.Count>7||catalog.Any(x=>x.MinimumCatalogCases is <0 or >20))
            throw new InvalidOperationException("Competency catalog scope inconsistent.");

        // No declaration transformed into practical evidence. The canonical
        // catalog floor is illustrative minimum coverage, not verified competence.
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new
        {
            memberId=plan.MemberId,role=plan.Role,planId=plan.PlanId,planStatus=plan.Status,
            declarationCount=counts.DeclarationCount,declarationIntegrityVerified=counts.DeclarationCount>0,
            status=plan.RequiredModules.Count==0?"EXECUTOR_HOMOLOGATION_REQUIRED":"AUTHENTICATED_COMPETENCY_EVIDENCE_REQUIRED",
            modules=catalog.Select(x=>new {moduleId=x.ModuleId,minimumCatalogCases=x.MinimumCatalogCases,
                catalogStatus=x.CatalogStatus,declaredPassedCount=counts.ByModule[x.ModuleId].Passed,
                declaredFailedCount=counts.ByModule[x.ModuleId].Failed,status="AUTHENTICATED_EVIDENCE_REQUIRED"}).ToArray(),
            practiceVerified=false,independentReviewVerified=false,certificationAuthorized=false,
            careerAuthorized=false,activationAuthorized=false,tradingAuthorized=false
        });
        if(bytes.Length>8192)throw new InvalidOperationException("Competency report exceeds capacity.");
        await RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();await tx.CommitAsync(ct);
        return bytes;
    }
}
