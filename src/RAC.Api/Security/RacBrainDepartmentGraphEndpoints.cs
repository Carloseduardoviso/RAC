using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Api.Security;

// Only the selected owner graph endpoint carries this boundary metadata.
internal static partial class RacBrainDepartmentGraphEndpoints
{
    private const string Path="/api/admin/brain/department-graph";
    private const string ReceiptPath="/api/admin/brain/department-graph-receipt";
    private static readonly Regex CanonicalReceiptTarget=new(
        @"\A/api/admin/brain/department-graph-receipt\?departmentId=([a-z0-9][a-z0-9-]{0,79})&limit=([1-9][0-9]{0,2})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private const int MaxRawTargetLength=150;
    private sealed class BoundaryMetadata { }
    private static readonly Regex CanonicalTarget=new(
        @"\A/api/admin/brain/department-graph\?departmentId=([a-z0-9][a-z0-9-]{0,79})&limit=([1-9][0-9]{0,2})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    internal static void MapRacBrainDepartmentGraph(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(KnowledgePreflightPath,ReadKnowledgePreflightAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
        endpoints.MapGet(Path,ReadAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
        endpoints.MapMethods(NominationPath,["GET","POST"],NominationAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
        endpoints.MapMethods(ReceiptPath,["GET","POST"],ReceiptAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
    }

    // Runs after routing and before authentication. Other endpoints pass through
    // unchanged; never bypass the existing owner policy or cookie validation.
    internal static void UseRacBrainGraphBoundary(this IApplicationBuilder app)
    {
        app.Use(async (context,next)=>
        {
            if(context.GetEndpoint()?.Metadata.GetMetadata<BoundaryMetadata>() is null)
            {
                await next(context);
                return;
            }
            context.Response.Headers.CacheControl="no-store";
            context.Response.OnStarting(()=>
            {
                context.Response.Headers.CacheControl="no-store";
                return Task.CompletedTask;
            });
            try {await next(context);}
            catch(Exception ex) when ((ex is SqlException or TimeoutException or InvalidOperationException) &&
                !context.Response.HasStarted&&!context.RequestAborted.IsCancellationRequested)
            {
                // This catches SQL/session validation failures even before
                // the handler executes. No diagnostic details in response.
                context.Response.Clear();
                context.Response.StatusCode=StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers.CacheControl="no-store";
            }
        });
    }

    private static async Task<IResult> ReadAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>MaxRawTargetLength||http.Request.ContentLength>0||
            http.Request.Headers.TransferEncoding.Count>0)
            return Results.BadRequest();
        var match=CanonicalTarget.Match(raw);
        if(!match.Success||!int.TryParse(match.Groups[2].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var limit)||
            limit>500)
            return Results.BadRequest();

        try
        {
            var graph=await RacBrainOwnerGraphAccess.ReadDepartmentAsync(factory,http.User,
                match.Groups[1].Value,limit,ct);
            // Explicit metadata-only response. No automatic serialization of
            // graph reasons, source objects, credentials or user/session data.
            return Results.Ok(new
            {
                scope=new{kind=graph.Scope.Kind,id=graph.Scope.Id},
                status=graph.Status,
                nodes=graph.Nodes.Select(node=>new
                {
                    id=node.Id,type=node.Type,
                    provenance=node.Provenance.Select(ToView).ToArray()
                }).ToArray(),
                relations=graph.Relations.Select(edge=>new
                {
                    fromId=edge.FromId,toId=edge.ToId,type=edge.Type,basis=edge.Basis,
                    provenance=ToView(edge.Provenance)
                }).ToArray(),
                snapshotSha256=graph.SnapshotSha256,
                authorizationVerified=false,originContentVerified=false,
                executionAuthorized=false,tradingAuthorized=false
            });
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(ArgumentException){return Results.BadRequest();}
        catch(Exception ex) when ((ex is SqlException or TimeoutException or InvalidOperationException) &&
            !ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }

    private static async Task<IResult> ReceiptAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>MaxRawTargetLength||http.Request.ContentLength>0||
            http.Request.Headers.TransferEncoding.Count>0)
            return Results.BadRequest();
        var match=CanonicalReceiptTarget.Match(raw);
        if(!match.Success||!int.TryParse(match.Groups[2].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var limit)||
            limit>500)
            return Results.BadRequest();

        var capture=HttpMethods.IsPost(http.Request.Method);
        if(capture)
        {
            // Existing CSRF middleware also guards unsafe methods. Keep the
            // explicit receipt mutation boundary closed if used independently.
            var csrf=http.Request.Headers[RacAuthentication.CsrfHeader];
            if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        try
        {
            var result=capture
                ?await RacBrainOwnerGraphAccess.CaptureReceiptAsync(factory,http.User,match.Groups[1].Value,limit,ct)
                :await RacBrainOwnerGraphAccess.CompareReceiptAsync(factory,http.User,match.Groups[1].Value,limit,ct);
            return Results.Ok(new
            {
                scope=new{kind="DEPARTMENT",id=result.DepartmentId},
                status=result.Status,
                current=ReceiptView(result.Current),
                receipt=result.Receipt is null?null:ReceiptView(result.Receipt),
                receiptChanged=result.ReceiptChanged,
                authorizationVerified=false,originContentVerified=false,
                executionAuthorized=false,tradingAuthorized=false
            });
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(ArgumentException){return Results.BadRequest();}
        catch(Exception ex) when ((ex is SqlException or TimeoutException or InvalidOperationException) &&
            !ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }

    private static object ReceiptView(RacBrainOwnerGraphAccess.RegistryReceipt receipt)=>new
    {
        originSha256=receipt.OriginSha256,memberCount=receipt.MemberCount,observedUtc=receipt.ObservedUtc
    };

    private sealed record ProvenanceView(string SourceId,string OriginType,string OriginReference,
        string OriginSha256,string BundleSha256,DateTimeOffset ObservedUtc,DateTimeOffset ExpiresUtc);
    private static ProvenanceView ToView(RacBrainProvenance origin)=>new(origin.SourceId,origin.OriginType,
        origin.OriginReference,origin.OriginSha256,origin.BundleSha256,origin.ObservedUtc,origin.ExpiresUtc);
}
