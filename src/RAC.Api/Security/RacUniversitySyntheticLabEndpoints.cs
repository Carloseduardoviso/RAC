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
    private const int MaxSyntheticLabBytes=8192;
    private static readonly Regex CanonicalSyntheticLabTarget=new(
        @"\A/api/admin/university/synthetic-lab\?memberId=([a-z0-9][a-z0-9_-]{0,79})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    private static async Task<IResult> ReadSyntheticLabAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>MaxRawTargetLength||http.Request.Path.Value!=SyntheticLabPath||
            http.Request.ContentLength>0||http.Request.Headers.TransferEncoding.Count>0||
            http.Request.Headers.ContentEncoding.Count>0)return Results.BadRequest();
        var match=CanonicalSyntheticLabTarget.Match(raw);
        if(!match.Success)return Results.BadRequest();
        try
        {
            var bytes=await ReadSyntheticLabProjectionAsync(factory,http.User,match.Groups[1].Value,ct);
            return Results.Bytes(bytes,"application/json; charset=utf-8");
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException or ArgumentException)&&
            !ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }

    private static async Task<byte[]> ReadSyntheticLabProjectionAsync(IDbContextFactory<RacDbContext> factory,
        ClaimsPrincipal principal,string memberId,CancellationToken ct)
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

        // Only the fixed V2 policy catalog. No user inputs for a scenario,
        // real agent calls, network, DB writes, declarations or assessment.
        var report=RacOrganizationTrainingExerciseV2.Run(plan);
        ValidateSyntheticLabReport(plan,report);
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

    private static void ValidateSyntheticLabReport(RacOrganizationTrainingPolicy.Plan plan,RacOrganizationTrainingExerciseV2.Report report)
    {
        if(report.Version!="RAC_TRAINING_EXERCISE_V2"||report.Mode!="EXERCISE_SIMULATION_ONLY"||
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
