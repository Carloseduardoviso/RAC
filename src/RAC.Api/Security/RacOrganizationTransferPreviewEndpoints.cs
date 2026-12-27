using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;

namespace RAC.Api.Security;

// Owner-authenticated, no-store metadata only. No transfer or permission change.
internal static class RacOrganizationTransferPreviewEndpoints
{
    private const string Path="/api/admin/organization/transfer-preview";
    private const string RegistryMigration="20261202004816_OrganizationRegistry";
    private static readonly Regex Target=new(
        @"\A/api/admin/organization/transfer-preview\?memberId=([a-z0-9][a-z0-9_-]{0,79})&expectedSupervisorId=([a-z0-9][a-z0-9_-]{0,79})&supervisorId=([a-z0-9][a-z0-9_-]{0,79})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    internal static void MapRacOrganizationTransferPreview(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Path,ReadAsync).WithMetadata(new RacUniversityCurriculumEndpoints.BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
    }

    private static async Task<IResult> ReadAsync(HttpContext context,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        var raw=context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>350||context.Request.Path.Value!=Path||context.Request.ContentLength>0||
            context.Request.Headers.TransferEncoding.Count>0||context.Request.Headers.ContentEncoding.Count>0)
            return Results.BadRequest();
        var match=Target.Match(raw);
        if(!match.Success)return Results.BadRequest();
        try
        {
            var (ownerId,sessionId)=RacUniversityCurriculumEndpoints.RequireOwnerPrincipal(context.User);
            await using var db=await factory.CreateDbContextAsync(ct);
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            await RacUniversityCurriculumEndpoints.RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
            if(!(await db.Database.GetAppliedMigrationsAsync(ct)).Contains(RegistryMigration,StringComparer.Ordinal))
                throw new InvalidOperationException("Registry unavailable.");
            var snapshot=await RacOrganizationTransferReader.ReadWithinTransactionAsync(db,match.Groups[1].Value,
                match.Groups[2].Value,match.Groups[3].Value,ct);
            // Explicit projection: no hierarchy/actor/credential/private data.
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new
            {
                memberId=snapshot.MemberId,currentSupervisorId=snapshot.CurrentSupervisorId,
                proposedSupervisorId=snapshot.ProposedSupervisorId,status=snapshot.Status,pendingTasks=snapshot.PendingTasks,
                openPositions=snapshot.OpenPositions,directReports=snapshot.DirectReports,evidenceSha256=snapshot.EvidenceSha256,
                independentReviewVerified=snapshot.IndependentReviewVerified,transferAuthorized=snapshot.TransferAuthorized,
                permissionChangeAuthorized=snapshot.PermissionChangeAuthorized,activationAuthorized=snapshot.ActivationAuthorized,
                tradingAuthorized=snapshot.TradingAuthorized
            });
            await RacUniversityCurriculumEndpoints.RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
            ct.ThrowIfCancellationRequested();await tx.CommitAsync(ct);
            return Results.Bytes(bytes,"application/json; charset=utf-8");
        }
        catch(RacOrganizationTransferReader.StaleSupervisorException){return Results.Conflict();}
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException or ArgumentException or JsonException)&&
            !ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }
}
