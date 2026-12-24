using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;

namespace RAC.Api.Security;

internal static partial class RacUniversityCurriculumEndpoints
{
    private const string LeadershipTaskEvidencePath="/api/admin/university/leadership-task-evidence";
    private static readonly Regex CanonicalLeadershipEvidenceTarget=new(
        @"\A/api/admin/university/leadership-task-evidence\?leaderId=([a-z0-9][a-z0-9_-]{0,79})&from=([0-9]{4}-[0-9]{2}-[0-9]{2})&until=([0-9]{4}-[0-9]{2}-[0-9]{2})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    private static async Task<IResult> ReadLeadershipTaskEvidenceAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>180||http.Request.Path.Value!=LeadershipTaskEvidencePath||
            http.Request.ContentLength>0||http.Request.Headers.TransferEncoding.Count>0||http.Request.Headers.ContentEncoding.Count>0)
            return Results.BadRequest();
        var match=CanonicalLeadershipEvidenceTarget.Match(raw);
        if(!match.Success||
            !DateOnly.TryParseExact(match.Groups[2].Value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var from)||
            !DateOnly.TryParseExact(match.Groups[3].Value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var until)||
            from>=until||until.DayNumber-from.DayNumber>366||until>DateOnly.FromDateTime(DateTime.UtcNow))
            return Results.BadRequest();
        try
        {
            var (ownerId,sessionId)=RequireOwnerPrincipal(http.User);
            await using var db=await factory.CreateDbContextAsync(ct);
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            await RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
            var applied=await db.Database.GetAppliedMigrationsAsync(ct);
            if(!applied.Contains(RegistryMigration,StringComparer.Ordinal)||
                !applied.Contains("20261125114928_RacAgentMessages",StringComparer.Ordinal)||
                !applied.Contains("20261125121842_RacAgentTasks",StringComparer.Ordinal))
                throw new InvalidOperationException("Leadership task evidence schema unavailable.");
            var evidence=await RacLeadershipPerformanceReader.ReadTaskEvidenceWithinTransactionAsync(db,match.Groups[1].Value,
                new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue),TimeSpan.Zero),
                new DateTimeOffset(until.ToDateTime(TimeOnly.MinValue),TimeSpan.Zero),ct);
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new
            {
                leaderId=evidence.LeaderId,from=from.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),
                until=until.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),
                status="CURRENT_TASK_STATE_SNAPSHOT_NOT_INDEPENDENT_REVIEW",
                taskCount=evidence.TaskCount,completed=evidence.Completed,completedWithReport=evidence.CompletedWithReport,
                failed=evidence.Failed,open=evidence.Open,acceptedDeliveries=evidence.AcceptedDeliveries,
                actualComputeCost=evidence.ActualComputeCost,independentReviewVerified=false,promotionAuthorized=false,
                activationAuthorized=false,tradingAuthorized=false
            });
            if(bytes.Length>4096)throw new InvalidOperationException("Leadership task report capacity exceeded.");
            await RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
            ct.ThrowIfCancellationRequested();
            await tx.CommitAsync(ct);
            return Results.Bytes(bytes,"application/json; charset=utf-8");
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException or ArgumentException or JsonException)
            &&!ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }
}
