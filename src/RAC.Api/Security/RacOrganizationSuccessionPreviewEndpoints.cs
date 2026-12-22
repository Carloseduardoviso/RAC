using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;

namespace RAC.Api.Security;

// Owner-only preview, not an authorization to change membership or permissions.
// Explicit allowlist avoids serializing internal history / training / member data.
internal static class RacOrganizationSuccessionPreviewEndpoints
{
    internal static void MapRacOrganizationSuccessionPreview(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/admin/organization/succession-preview",ReadAsync)
            .RequireAuthorization("RacWalletOwner");
    }

    private static async Task<IResult> ReadAsync(IDbContextFactory<RacDbContext> factory,
        HttpContext context,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        var query=context.Request.Query;
        if(query.Count!=2||!query.TryGetValue("outgoingId",out var outgoing)||
            !query.TryGetValue("successorId",out var successor)||outgoing.Count!=1||successor.Count!=1||
            !ValidIdentity(outgoing[0])||!ValidIdentity(successor[0]))
            return Results.BadRequest(new{error="Invalid succession preview query."});

        // An older schema is unavailable evidence, never a negative or empty assessment.
        await using(var db=await factory.CreateDbContextAsync(ct))
        {
            var applied=await db.Database.GetAppliedMigrationsAsync(ct);
            if(!applied.Contains("20261222184309_OrganizationTrainingAssessmentAudit",StringComparer.Ordinal))
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        try
        {
            var snapshot=await new RacOrganizationSuccessionReader(factory).ReadAsync(outgoing[0]!,successor[0]!,ct);
            return Results.Ok(new {
                snapshot.Reason,
                Outgoing=MemberPreview(snapshot.Outgoing),
                Successor=MemberPreview(snapshot.Successor),
                ProposedReassignmentCount=snapshot.ProposedReassignments.Count,
                snapshot.TrainingDeclarationCount,
                snapshot.LatestTrainingDeclarationStatus,
                snapshot.EvidenceSha256,
                snapshot.MemoryContinuityVerified,
                snapshot.SuccessorHomologated,
                snapshot.TransferAuthorized,
                snapshot.DeactivationAuthorized,
                snapshot.ActivationAuthorized,
                snapshot.TradingAuthorized
            });
        }
        catch(ArgumentException)
        {
            return Results.Conflict(new{error="Succession preview evidence unavailable."});
        }
        catch(InvalidOperationException)
        {
            return Results.Conflict(new{error="Succession preview evidence unavailable."});
        }
    }

    private static object MemberPreview(RacOrganizationDrainReader.Snapshot snapshot)=>new {
        snapshot.MemberId,snapshot.State,snapshot.PendingTasks,snapshot.OpenPositions,snapshot.DirectReports
    };

    private static bool ValidIdentity(string? value)=>value is {Length:>0 and <=80}&&
        char.IsAsciiLetterOrDigit(value[0])&&value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
}
