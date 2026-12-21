using RAC.Api.Security;
using RAC.Application;
using RAC.Infrastructure;
using System.Security.Claims;
using System.Text.Json;

namespace RAC.Api;

// Exports only the canonical digest manifest. It does not sign, approve, or upload evidence.
public sealed class RacResearchCustodySnapshotExport(RacResearchCustodySnapshotReader reader,Guid streamId)
{
    public Task<ResearchCustodySnapshotAttestation.Snapshot> CaptureAsync(Guid reviewerId,DateTimeOffset now,CancellationToken ct)=>
        reader.CaptureForHumanAsync(streamId,reviewerId,now,ct);
}

public static class RacResearchCustodySnapshotExportEndpoints
{
    public static void MapRacResearchCustodySnapshotExport(this WebApplication app)
    {
        app.MapGet("/api/ana/research/custody-snapshot",async (HttpContext context,CancellationToken ct)=>
        {
            context.Response.Headers.CacheControl="no-store";
            context.Response.Headers["X-Content-Type-Options"]="nosniff";
            var identities=context.User.Identities.Where(x=>x.IsAuthenticated).ToArray();
            if(identities.Length!=1 || identities[0].AuthenticationType!=RacAuthentication.Scheme ||
                !Guid.TryParse(identities[0].FindFirst(ClaimTypes.NameIdentifier)?.Value,out var reviewer) ||
                identities[0].FindFirst(ClaimTypes.Role)?.Value is not ("Administrator" or "RiskReviewer"))
                return Results.StatusCode(403);
            var exporter=context.RequestServices.GetService<RacResearchCustodySnapshotExport>();
            if(exporter is null)return Results.Json(new{State="DISABLED",TradingAuthorized=false},statusCode:503);
            try
            {
                var snapshot=await exporter.CaptureAsync(reviewer,DateTimeOffset.UtcNow,ct);
                if(snapshot.Integrity!="MATCHED")
                    return Results.Conflict(new{State="CUSTODY_EVIDENCE_INCOMPLETE",TradingAuthorized=false});
                // Do not use the application's Web JSON naming policy: offline verification requires exact canonical bytes.
                var bytes=JsonSerializer.SerializeToUtf8Bytes(snapshot);
                if(bytes.Length>ResearchCustodyTrustManifest.MaximumManifestBytes)
                    return Results.Json(new{State="UNAVAILABLE",TradingAuthorized=false},statusCode:503);
                // Convenience fingerprint only. The verifier must obtain its trusted pin independently.
                context.Response.Headers["X-RAC-Checkpoint-SHA256"]=ResearchCustodySnapshotAttestation.CheckpointSha256(snapshot);
                context.Response.Headers["X-RAC-Trading-Authorized"]="false";
                return Results.File(bytes,"application/json","rac-custody-snapshot.json",enableRangeProcessing:false);
            }
            catch(UnauthorizedAccessException){return Results.StatusCode(403);}
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(Exception){return Results.Json(new{State="UNAVAILABLE",TradingAuthorized=false},statusCode:503);}
        }).RequireAuthorization("RacHumanScientificReviewer");
    }
}
