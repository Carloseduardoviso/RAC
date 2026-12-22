using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using RAC.Api.Security;
using RAC.Application;
using RAC.Domain;

namespace RAC.Api.Services;

/// <summary>Owner-only stateless fictional simulation, without financial storage or external services.</summary>
public static class RacPatrimonialSimulationEndpoints
{
    private const string Path="/api/admin/patrimonial-simulation";
    private const int MaximumBodyBytes=65536;
    private static readonly JsonSerializerOptions InputOptions=new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive=false,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties=false,
        RespectRequiredConstructorParameters=true,
        NumberHandling=JsonNumberHandling.Strict,
        MaxDepth=24
    };

    public static IEndpointRouteBuilder MapRacPatrimonialSimulation(this IEndpointRouteBuilder app)
    {
        app.MapPost(Path,SimulateAsync).RequireAuthorization("RacWalletOwner");
        return app;
    }

    private static async Task<IResult> SimulateAsync(HttpContext http,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        // RacSession validates an enabled persisted user and session. No user/provider identifiers
        // are accepted as authorization evidence in the body, query or headers.
        var identities=http.User.Identities.Where(i=>i.IsAuthenticated&&i.AuthenticationType==RacAuthentication.Scheme).ToArray();
        if(identities.Length!=1)return Results.Unauthorized();
        var ids=identities[0].FindAll(ClaimTypes.NameIdentifier).ToArray();
        var roles=identities[0].FindAll(ClaimTypes.Role).ToArray();
        if(ids.Length!=1||!Guid.TryParseExact(ids[0].Value,"D",out var owner)||owner==Guid.Empty||
            roles.Length!=1||roles[0].Value!=RacRoles.Administrator)return Results.Unauthorized();
        if(http.Request.QueryString.HasValue||
            !string.Equals(http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()?.RawTarget,
                Path,StringComparison.Ordinal))return Invalid();
        if(!http.Request.HasJsonContentType())return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if(http.Request.ContentLength>MaximumBodyBytes)return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        var buffer=new byte[MaximumBodyBytes+1];
        try
        {
            // Bounded read even for chunked bodies, before any JSON deserialization.
            var used=0;
            while(used<buffer.Length)
            {
                var count=await http.Request.Body.ReadAsync(buffer.AsMemory(used),ct);
                if(count==0)break;
                used+=count;
            }
            if(used>MaximumBodyBytes)return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var request=JsonSerializer.Deserialize<RacPatrimonialSimulationRequest>(buffer.AsSpan(0,used),InputOptions);
            if(request is null)return Invalid();
            return Results.Ok(RacPatrimonialSimulation.Evaluate(request));
        }
        catch(Exception ex)when(ex is JsonException or ArgumentException or OverflowException)
        {return Invalid();}
        finally{Array.Clear(buffer);}
    }

    private static IResult Invalid()=>Results.BadRequest(new{error="Invalid synthetic patrimonial simulation."});
}
