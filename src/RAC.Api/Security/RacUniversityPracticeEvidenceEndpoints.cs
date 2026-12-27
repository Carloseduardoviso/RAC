using System.Data;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api.Security;

internal static partial class RacUniversityCurriculumEndpoints
{
    private const string PracticePath="/api/admin/university/practice-evidence";
    private const string AssessmentMigration="20261222184309_OrganizationTrainingAssessmentAudit";
    private const int MaxPracticeDeclarations=RacOrganizationTrainingAssessmentStore.MaxDeclarationsPerPlan;
    private const int MaxPracticeRawTargetLength=240;
    private static readonly Regex CanonicalPracticeTarget=new(
        @"\A/api/admin/university/practice-evidence\?memberId=([a-z0-9][a-z0-9_-]{0,79})&moduleId=([A-Z][A-Z0-9_]{0,79})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    private static async Task<IResult> ReadPracticeAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,
        CancellationToken ct)
    {
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>MaxPracticeRawTargetLength||http.Request.ContentLength>0||
            http.Request.Headers.TransferEncoding.Count>0)return Results.BadRequest();
        var match=CanonicalPracticeTarget.Match(raw);
        if(!match.Success)return Results.BadRequest();

        try
        {
            var memberId=match.Groups[1].Value;var moduleId=match.Groups[2].Value;
            var report=await ReadPracticeReportAsync(factory,http.User,memberId,moduleId,ct);
            // Scope is the current curriculum, not an evidence source. No actor,
            // declaration identity, evidence hash, observation, text or memory.
            return Results.Ok(new
            {
                memberId,moduleId,planId=report.PlanId,
                declarationCount=report.DeclarationCount,
                moduleDeclarationCount=report.Passed+report.Failed,
                declaredPassedCount=report.Passed,declaredFailedCount=report.Failed,
                moduleStatus=report.Passed==0&&report.Failed==0?"NO_DECLARATION":
                    report.Passed>0&&report.Failed>0?"MIXED_DECLARATIONS":
                    report.Passed>0?"DECLARED_PASSED_ONLY":"DECLARED_FAILED_ONLY",
                declarationIntegrityVerified=report.DeclarationCount>0,
                status="AUTHENTICATED_EVIDENCE_REQUIRED",
                lessonValidated=false,practiceVerified=false,certificationAuthorized=false,
                activationAuthorized=false,tradingAuthorized=false
            });
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException or JsonException) &&
            !ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }

    private sealed record PracticeReport(string PlanId,int DeclarationCount,int Passed,int Failed);

    private static async Task<PracticeReport> ReadPracticeReportAsync(IDbContextFactory<RacDbContext> factory,
        ClaimsPrincipal principal,string memberId,string moduleId,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (ownerId,sessionId)=RequireOwnerPrincipal(principal);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
        var applied=await db.Database.GetAppliedMigrationsAsync(ct);
        if(!applied.Contains(RegistryMigration,StringComparer.Ordinal)||
            !applied.Contains(AssessmentMigration,StringComparer.Ordinal))
            throw new InvalidOperationException("Training assessment schema unavailable.");
        var curriculum=await ReadCurrentCurriculumAsync(db,memberId,ct);
        var plan=curriculum.Plan;
        if(!plan.RequiredModules.Contains(moduleId,StringComparer.Ordinal))
            throw new UnauthorizedAccessException("Practice module scope unavailable.");

        var counts=await ReadPracticeCountsWithinTransactionAsync(db,plan,ct);
        var selected=counts.ByModule[moduleId];
        await RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return new(plan.PlanId,counts.DeclarationCount,selected.Passed,selected.Failed);
    }

    private sealed record PracticeCounts(int DeclarationCount,Dictionary<string,(int Passed,int Failed)> ByModule);

    private static async Task<PracticeCounts> ReadPracticeCountsWithinTransactionAsync(RacDbContext db,
        RAC.Application.RacOrganizationTrainingPolicy.Plan plan,CancellationToken ct,
        ICollection<RAC.Application.RacOrganizationTrainingPolicy.Observation>? retrainingObservations=null)
    {
        if(db.Database.CurrentTransaction is null)throw new InvalidOperationException("Active transaction required.");
        var memberId=plan.MemberId;
        // Bounded exactly to the current member and plan. Old plans and other
        // members cannot influence counts. Integrity inspection needs metadata
        // including actor and canonical declaration bytes internally, but none
        // of these fields are returned or logged. DATALENGTH protects against
        // an oversized or malformed row before materialization.
        var declarations=await db.OrganizationTrainingAssessments.AsNoTracking()
            .Where(x=>x.MemberId==memberId&&x.PlanId==plan.PlanId)
            .OrderBy(x=>x.AssessmentSha256).Take(MaxPracticeDeclarations+1)
            .Select(x=>new RacOrganizationTrainingAssessmentRecord
            {
                AssessmentSha256=x.AssessmentSha256,MemberId=x.MemberId,PlanId=x.PlanId,
                SubmittedById=x.SubmittedById,AssessmentStatus=x.AssessmentStatus,
                VerificationStatus=x.VerificationStatus,RecordedUtc=x.RecordedUtc,
                EvidenceJson=EF.Functions.DataLength(x.EvidenceJson)<=RacOrganizationTrainingDeclarationIntegrity.MaxJsonChars*2
                    ?x.EvidenceJson:""
            }).ToArrayAsync(ct);
        if(declarations.Length>MaxPracticeDeclarations||
            declarations.Select(x=>x.AssessmentSha256).Distinct(StringComparer.Ordinal).Count()!=declarations.Length)
            throw new InvalidOperationException("Training declaration capacity or identity conflict.");
        var now=DateTimeOffset.UtcNow;
        var counts=plan.RequiredModules.ToDictionary(x=>x,_=>(Passed:0,Failed:0),StringComparer.Ordinal);
        foreach(var declaration in declarations)
        {
            ct.ThrowIfCancellationRequested();
            // All rows in the scope must be valid V1 declarations. Never
            // return partial counts after corruption, even if the selected
            // module is absent from the malformed row.
            if(!RacOrganizationTrainingDeclarationIntegrity.Inspect(plan,declaration,now).DeclarationIntegrityVerified)
                throw new InvalidOperationException("Training declaration integrity unavailable.");
            using var envelope=JsonDocument.Parse(declaration.EvidenceJson,new JsonDocumentOptions{MaxDepth=16});
            foreach(var observation in envelope.RootElement.GetProperty("Observations").EnumerateArray())
            {
                var module=observation.GetProperty("ModuleId").GetString();
                if(module is null||!counts.TryGetValue(module,out var row))
                    throw new InvalidOperationException("Declaration module scope unavailable.");
                var passed=observation.GetProperty("Passed").GetBoolean();
                counts[module]=passed?(row.Passed+1,row.Failed):(row.Passed,row.Failed+1);
                if(retrainingObservations is not null)
                    retrainingObservations.Add(new(module,observation.GetProperty("EvidenceSha256").GetString()!,
                        passed,observation.GetProperty("ObservedUtc").GetDateTimeOffset(),plan.PlanId));
            }
        }
        // Negative and affirmative declarations coexist in the aggregate;
        // none constitutes authenticated practical evidence.
        return new(declarations.Length,counts);
    }
}
