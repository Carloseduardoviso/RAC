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
    private const string SyntheticLabPath="/api/admin/university/synthetic-lab";
    private const string SyntheticLabCatalogPath="/api/admin/university/synthetic-lab-catalog";
    private const int MaxSyntheticLabBytes=8192;
    private static readonly Regex CanonicalSyntheticLabTarget=new(
        @"\A/api/admin/university/synthetic-lab\?memberId=([a-z0-9][a-z0-9_-]{0,79})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    private static readonly Regex CanonicalSyntheticLabCatalogTarget=new(
        @"\A/api/admin/university/synthetic-lab-catalog\?memberId=([a-z0-9][a-z0-9_-]{0,79})&version=([3456])\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    private static async Task<IResult> ReadSyntheticLabAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        var catalog=http.Request.Path.Value==SyntheticLabCatalogPath;
        if(raw is null||raw.Length>(catalog?160:MaxRawTargetLength)||(!catalog&&http.Request.Path.Value!=SyntheticLabPath)||
            http.Request.ContentLength>0||http.Request.Headers.TransferEncoding.Count>0||
            http.Request.Headers.ContentEncoding.Count>0)return Results.BadRequest();
        var match=(catalog?CanonicalSyntheticLabCatalogTarget:CanonicalSyntheticLabTarget).Match(raw);
        if(!match.Success)return Results.BadRequest();
        try
        {
            var bytes=await ReadSyntheticLabProjectionAsync(factory,http.User,match.Groups[1].Value,catalog?match.Groups[2].Value:"2",ct);
            return Results.Bytes(bytes,"application/json; charset=utf-8");
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException or ArgumentException)&&
            !ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }

    private static async Task<byte[]> ReadSyntheticLabProjectionAsync(IDbContextFactory<RacDbContext> factory,
        ClaimsPrincipal principal,string memberId,string version,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (ownerId,sessionId)=RequireOwnerPrincipal(principal);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
        var applied=await db.Database.GetAppliedMigrationsAsync(ct);
        if(!applied.Contains(RegistryMigration,StringComparer.Ordinal))
            throw new InvalidOperationException("Organization registry unavailable.");
        var curriculum=await ReadCurrentCurriculumAsync(db,memberId,ct);
        var plan=curriculum.Plan;
        ct.ThrowIfCancellationRequested();

        // Select exactly one fixed catalog. V3/V4/V5/V6 are independent of V1/V2.
        var report=SelectSyntheticLabReport(plan,version);
        ValidateSyntheticLabReport(plan,report,version);
        // Explicit projection: no InputJson, actor, internal IDs, symbols,
        // source/provenance metadata, evidence references or role claims.
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new{
            memberId=plan.MemberId,planId=plan.PlanId,planStatus=plan.Status,
            version=report.Version,mode=report.Mode,simulationSha256=report.EvidenceSha256,
            modules=report.Modules.Select(m=>new{moduleId=m.ModuleId,status=m.Status,
                cases=m.Cases.Select(c=>new{caseId=c.Id,expected=c.Expected,observed=c.Observed,matchesExpected=c.MatchesExpected}).ToArray()
            }).ToArray(),
            agentExecutionVerified=false,trainingApproved=false,certificationAuthorized=false,
            activationAuthorized=false,tradingAuthorized=false
        });
        if(bytes.Length>MaxSyntheticLabBytes)throw new InvalidOperationException("Synthetic lab result exceeds capacity.");
        // The current member and persisted owner/session share one Serializable
        // snapshot. Recheck expiry after running the local bounded catalog.
        await RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return bytes;
    }

    private sealed record SyntheticLabResult(string Version,string Mode,string PlanId,string PlanStatus,
        IReadOnlyList<RacOrganizationTrainingExercise.Module> Modules,string EvidenceSha256,
        bool AgentExecutionVerified,bool TrainingApproved,bool ActivationAuthorized,bool TradingAuthorized);

    private static SyntheticLabResult SelectSyntheticLabReport(RacOrganizationTrainingPolicy.Plan plan,string version)
    {
        switch(version)
        {
            case "2":
                var v2=RacOrganizationTrainingExerciseV2.Run(plan);
                return new(v2.Version,v2.Mode,v2.PlanId,v2.PlanStatus,v2.Modules,v2.EvidenceSha256,
                    v2.AgentExecutionVerified,v2.TrainingApproved,v2.ActivationAuthorized,v2.TradingAuthorized);
            case "3":
                var v3=RacOrganizationTrainingExerciseV3.Run(plan);
                if(!RacOrganizationTrainingExerciseV3.Verify(plan,v3))
                    throw new InvalidOperationException("Synthetic lab integrity rejected.");
                return new(v3.Version,v3.Mode,v3.PlanId,v3.PlanStatus,v3.Modules,v3.EvidenceSha256,
                    v3.AgentExecutionVerified,v3.TrainingApproved,v3.ActivationAuthorized,v3.TradingAuthorized);
            case "4":
                var v4=RacOrganizationTrainingExerciseV4.Run(plan);
                if(v4.CertificationAuthorized||!RacOrganizationTrainingExerciseV4.Verify(plan,v4))
                    throw new InvalidOperationException("Synthetic lab integrity rejected.");
                return new(v4.Version,v4.Mode,v4.PlanId,v4.PlanStatus,v4.Modules,v4.EvidenceSha256,
                    v4.AgentExecutionVerified,v4.TrainingApproved,v4.ActivationAuthorized,v4.TradingAuthorized);
            case "5":
                var v5=RacOrganizationTrainingExerciseV5.Run(plan);
                if(v5.CertificationAuthorized||!RacOrganizationTrainingExerciseV5.Verify(plan,v5))
                    throw new InvalidOperationException("Synthetic lab integrity rejected.");
                return new(v5.Version,v5.Mode,v5.PlanId,v5.PlanStatus,v5.Modules,v5.EvidenceSha256,
                    v5.AgentExecutionVerified,v5.TrainingApproved,v5.ActivationAuthorized,v5.TradingAuthorized);
            case "6":
                var v6=RacOrganizationTrainingExerciseV6.Run(plan);
                if(v6.CertificationAuthorized||!RacOrganizationTrainingExerciseV6.Verify(plan,v6))
                    throw new InvalidOperationException("Synthetic lab integrity rejected.");
                return new(v6.Version,v6.Mode,v6.PlanId,v6.PlanStatus,v6.Modules,v6.EvidenceSha256,
                    v6.AgentExecutionVerified,v6.TrainingApproved,v6.ActivationAuthorized,v6.TradingAuthorized);
            default:throw new ArgumentException("Unsupported synthetic catalog.");
        }
    }

    private static void ValidateSyntheticLabReport(RacOrganizationTrainingPolicy.Plan plan,SyntheticLabResult report,string version)
    {
        if(report.Version!="RAC_TRAINING_EXERCISE_V"+version||report.Mode!="EXERCISE_SIMULATION_ONLY"||
            report.PlanId!=plan.PlanId||report.PlanStatus!=plan.Status||
            report.EvidenceSha256 is not {Length:64} hash||!hash.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F')||
            report.Modules.Count>7||!report.Modules.Select(m=>m.ModuleId).SequenceEqual(plan.RequiredModules,StringComparer.Ordinal)||
            report.AgentExecutionVerified||report.TrainingApproved||report.ActivationAuthorized||report.TradingAuthorized)
            throw new InvalidOperationException("Synthetic lab result inconsistent.");
        var caseIds=new HashSet<string>(StringComparer.Ordinal);
        foreach(var module in report.Modules)
        {
            var cases=module.Cases;
            var expectedStatus=cases.Count==0?"NOT_VERIFIED":
                cases.All(c=>c.MatchesExpected)?"SIMULATED_POLICY_CASES":"SIMULATED_POLICY_MISMATCH";
            if(module.Status!=expectedStatus||cases.Count>4||
                module.ModuleId.Length is <1 or >80||!module.ModuleId.All(IsSyntheticToken))
                throw new InvalidOperationException("Synthetic lab module inconsistent.");
            foreach(var c in cases)
            {
                if(c.Id.Length is <1 or >80||!c.Id.All(IsSyntheticToken)||!caseIds.Add(c.Id)||
                    !SafeSyntheticOutcome(c.Expected)||!SafeSyntheticOutcome(c.Observed))
                    throw new InvalidOperationException("Synthetic lab case inconsistent.");
            }
        }
    }
    private static bool IsSyntheticToken(char c)=>char.IsAsciiLetterUpper(c)||char.IsAsciiDigit(c)||c=='_';
    private static bool SafeSyntheticOutcome(string text)=>text.Length is >=1 and <=160&&
        text.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '|' or ',');
}
