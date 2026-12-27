using System.Data;
using Microsoft.EntityFrameworkCore.Storage;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Api.Security;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api.Services;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BrokerMetadataCreateRequest(string Provider, string Environment,
    string DisplayName, string ReferenceCurrency);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BrokerMetadataUpdateRequest(string DisplayName, string ReferenceCurrency,
    string State, string Version);

/// <summary>Authenticated metadata and cached public diagnostics only. No provider call or financial authorization.</summary>
public static class BrokerAccountMetadataEndpoints
{
    private const string Path = "/api/admin/broker-accounts";

    public static IServiceCollection AddBrokerAccountMetadata(this IServiceCollection services)
    {
        // Reuse the already configured, anonymous public market adapter.
        // Merely registering it does not query the provider.
        services.AddSingleton(sp => new BrokerPublicMarketRegistry(
            [sp.GetRequiredService<BinancePublicMarketClient>()]));
        services.AddSingleton(sp => new BrokerAccountDirectoryPolicy(
            sp.GetRequiredService<BrokerPublicMarketRegistry>(),
            [new("BINANCE",BrokerEnvironment.Paper,BrokerCapability.PublicReferenceQuotes)]));
        services.AddScoped<BrokerAccountMetadataStore>();
        return services;
    }

    public static IEndpointRouteBuilder MapBrokerAccountMetadataEndpoints(this IEndpointRouteBuilder app)
    {
        var group=app.MapGroup(Path).RequireAuthorization("RacWalletOwner");
        group.AddEndpointFilter(async (context,next)=>
        {
            context.HttpContext.Response.Headers.CacheControl="no-store";
            return await next(context);
        });
        group.MapGet("/", ListAsync);
        group.MapGet("/providers", Providers);
        group.MapGet("/{accountId:guid}/{provider}/{environment}", GetAsync);
        group.MapGet("/{accountId:guid}/{provider}/{environment}/public-feed-status", PublicFeedStatusAsync);
        group.MapPost("/", CreateAsync);
        group.MapPut("/{accountId:guid}/{provider}/{environment}", UpdateAsync);
        return app;
    }

    private static async Task<IResult> ListAsync(HttpContext http, BrokerAccountMetadataStore store,CancellationToken ct)
    {
        if (!TryOwner(http,out var owner)) return Results.Unauthorized();
        try
        {
            var rows=await store.ListForOwnerAsync(owner,OwnerFence(http,owner),ct);
            return Results.Ok(new { accounts=rows.Select(Response).ToArray(), tradingAuthorized=false });
        }
        catch (UnauthorizedAccessException) { return Forbidden(); }
        catch (ArgumentException) { return Conflict(); }
        catch (Exception ex) when(ex is SqlException or DbUpdateException) { return Unavailable(); }
    }

    private static async Task<IResult> Providers(HttpContext http,BrokerAccountDirectoryPolicy policy,
        BrokerAccountMetadataStore store,CancellationToken ct)
    {
        if (!TryOwner(http,out var owner)) return Results.Unauthorized();
        try
        {
            await store.VerifyOwnerAsync(owner,OwnerFence(http,owner),ct);
            return Results.Ok(new
            {
                providers=policy.Providers.Select(p=>new
                {
                    p.Provider, environment=EnvironmentName(p.Environment),
                    declaredCapabilities=Names(p.DeclaredCapabilities),
                    registeredCapabilities=Names(p.RegisteredCapabilities),
                    p.OperationallyVerified, tradingAuthorized=false
                }).ToArray(),
                tradingAuthorized=false
            });
        }
        catch(UnauthorizedAccessException) { return Forbidden(); }
        catch(Exception ex) when(ex is SqlException or DbUpdateException) { return Unavailable(); }
    }

    private static async Task<IResult> GetAsync(Guid accountId,string provider,string environment,
        HttpContext http,BrokerAccountMetadataStore store,CancellationToken ct)
    {
        if (!TryOwner(http,out var owner)) return Results.Unauthorized();
        if (!TryScope(accountId,provider,environment,out var scope)) return Invalid();
        try
        {
            var row=await store.GetForOwnerAsync(owner,scope!,OwnerFence(http,owner),ct);
            return row is null?Results.NotFound():Results.Ok(Response(row));
        }
        catch (UnauthorizedAccessException) { return Forbidden(); }
        catch (ArgumentException) { return Conflict(); }
        catch (Exception ex) when(ex is SqlException or DbUpdateException) { return Unavailable(); }
    }

    private static async Task<IResult> PublicFeedStatusAsync(Guid accountId,string provider,string environment,
        HttpContext http,BrokerAccountMetadataStore store,CancellationToken ct)
    {
        if (!TryOwner(http,out var owner)) return Results.Unauthorized();
        if (!TryScope(accountId,provider,environment,out var scope)) return Invalid();
        var literal=$"{Path}/{accountId:D}/{provider}/{environment}/public-feed-status";
        if (http.Request.QueryString.HasValue || http.Request.ContentLength>0 ||
            http.Request.Headers.ContainsKey("Transfer-Encoding") ||
            !string.Equals(http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()?.RawTarget,
                literal,StringComparison.Ordinal)) return Invalid();
        try
        {
            var snapshot=await store.ReadPublicFeedForOwnerAsync(owner,scope!,OwnerFence(http,owner),ct);
            if(snapshot is null)return Results.NotFound();
            var assessment=BrokerPublicFeedStatusAssessment.NotEnabled();
            if(snapshot.Enabled)
            {
                // Health is asynchronous in-memory metadata only; the account and
                // bounded quote cache were read in one authenticated SQL snapshot.
                var health=http.RequestServices.GetService<RacMarketDataService>()?.Health;
                assessment=BrokerPublicFeedStatusAssessment.Evaluate(snapshot.Quotes,health,DateTimeOffset.UtcNow);
            }
            return Results.Ok(new
            {
                accountId,provider,environment,assessment.Status,assessment.QuoteCount,
                assessment.ExpectedQuoteCount,assessment.ObservedUtc,
                diagnosticScope=BrokerPublicFeedStatusAssessment.DiagnosticScope,
                assessment.PrivateConnectionVerified,assessment.TradingAuthorized
            });
        }
        catch (UnauthorizedAccessException) { return Forbidden(); }
        catch (ArgumentException) { return Conflict(); }
        catch (Exception ex) when(ex is SqlException or DbUpdateException) { return Unavailable(); }
    }
    private static async Task<IResult> CreateAsync(BrokerMetadataCreateRequest request,HttpContext http,
        BrokerAccountMetadataStore store,CancellationToken ct)
    {
        if (!TryOwner(http,out var owner)) return Results.Unauthorized();
        if (request is null || !TryScope(Guid.NewGuid(),request.Provider,request.Environment,out var scope))
            return Invalid();
        try
        {
            var row=await store.RegisterForOwnerAsync(owner,scope!,request.DisplayName,request.ReferenceCurrency,OwnerFence(http,owner),ct);
            return Results.Created($"{Path}/{row.Profile.Scope.AccountId:D}/{row.Profile.Scope.Provider}/{EnvironmentName(row.Profile.Scope.Environment)}",
                Response(row));
        }
        catch (UnauthorizedAccessException) { return Forbidden(); }
        catch (ArgumentException) { return Invalid(); }
        catch (InvalidOperationException) { return Conflict(); }
        catch (Exception ex) when(ex is SqlException or DbUpdateException) { return Unavailable(); }
    }
    private static async Task<IResult> UpdateAsync(Guid accountId,string provider,string environment,
        BrokerMetadataUpdateRequest request,HttpContext http,BrokerAccountMetadataStore store,CancellationToken ct)
    {
        if (!TryOwner(http,out var owner)) return Results.Unauthorized();
        if (request is null || !TryScope(accountId,provider,environment,out var scope) ||
            !TryVersion(request.Version,out var version)) return Invalid();
        var state=request.State switch
        {
            "DISABLED"=>BrokerAccountState.Disabled,
            "PAPER_PUBLIC_READ_ENABLED"=>BrokerAccountState.PaperPublicReadEnabled,
            _=>(BrokerAccountState)0
        };
        if (!Enum.IsDefined(state)) return Invalid();
        try
        {
            var row=await store.UpdateForOwnerAsync(owner,scope!,version!,request.DisplayName,request.ReferenceCurrency,
                state,OwnerFence(http,owner),ct);
            return Results.Ok(Response(row));
        }
        catch (KeyNotFoundException) { return Results.NotFound(); }
        catch (UnauthorizedAccessException) { return Forbidden(); }
        catch (ArgumentException) { return Invalid(); }
        catch (InvalidOperationException) { return Conflict(); }
        catch (Exception ex) when(ex is SqlException or DbUpdateException) { return Unavailable(); }
    }

    private static bool TryOwner(HttpContext http,out Guid ownerId)
    {
        var proof=RacAnaChecklistSessionVerifier.ExactOwner(http.User);
        ownerId=proof?.OwnerId??Guid.Empty;
        return proof is not null;
    }

    private static Func<RacDbContext,CancellationToken,Task> OwnerFence(HttpContext http,Guid ownerId)
    {
        var principal=http.User;
        var proof=RacAnaChecklistSessionVerifier.ExactOwner(principal);
        if(proof is null||proof.OwnerId!=ownerId)
            throw new UnauthorizedAccessException("Exact owner session required.");
        return async(db,ct)=>
        {
            // Use the very same serializable transaction as the metadata operation,
            // and the exact persisted ticket identity, never a replacement session.
            if(db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel!=IsolationLevel.Serializable)
                throw new InvalidOperationException("Owner session transaction required.");
            var row=await(from session in db.UserSessions.AsNoTracking()
                          join user in db.Users.AsNoTracking() on session.UserId equals user.Id
                          where session.Id==proof.SessionId&&user.Id==proof.OwnerId
                          select new{user.Enabled,user.Role,user.UserName,user.PasswordHash,session.ExpiresUtc})
                .SingleOrDefaultAsync(ct);
            ct.ThrowIfCancellationRequested();
            if(row is null||!row.Enabled||row.Role!=RacRoles.Administrator||
                row.UserName!=proof.Name||row.ExpiresUtc<=DateTimeOffset.UtcNow||
                !RacAuthentication.MatchesPasswordVersion(principal,row.PasswordHash))
                throw new UnauthorizedAccessException("Current owner session required.");
        };
    }

    private static bool TryScope(Guid id,string provider,string environment,out BrokerAccountScope? scope)
    {
        scope=null;
        var parsed=environment switch
        {
            "PAPER"=>BrokerEnvironment.Paper,
            "TESTNET"=>BrokerEnvironment.Testnet,
            "REAL"=>BrokerEnvironment.Real,
            _=>(BrokerEnvironment)0
        };
        if (id==Guid.Empty || !BrokerAccountScope.IsProviderId(provider) || !Enum.IsDefined(parsed)) return false;
        scope=new BrokerAccountScope(id,provider,parsed);
        return true;
    }

    private static bool TryVersion(string? input,out byte[]? version)
    {
        version=null;
        if (input is not {Length:12}) return false;
        Span<byte> bytes=stackalloc byte[8];
        if (!Convert.TryFromBase64String(input,bytes,out var count) || count!=bytes.Length ||
            Convert.ToBase64String(bytes)!=input) return false;
        version=bytes.ToArray();
        return true;
    }

    private static object Response(BrokerAccountMetadataSnapshot row)=>new
    {
        row.Profile.Scope.AccountId,
        row.Profile.Scope.Provider,
        environment=EnvironmentName(row.Profile.Scope.Environment),
        row.Profile.DisplayName,row.Profile.ReferenceCurrency,
        state=row.Profile.State==BrokerAccountState.PaperPublicReadEnabled?"PAPER_PUBLIC_READ_ENABLED":"DISABLED",
        version=Convert.ToBase64String(row.Version),row.CreatedUtc,row.UpdatedUtc,
        tradingAuthorized=false
    };

    private static string EnvironmentName(BrokerEnvironment environment)=>environment switch
    {
        BrokerEnvironment.Paper=>"PAPER",
        BrokerEnvironment.Testnet=>"TESTNET",
        BrokerEnvironment.Real=>"REAL",
        _=>throw new ArgumentOutOfRangeException(nameof(environment))
    };

    private static string[] Names(BrokerCapability capability)=>Enum.GetValues<BrokerCapability>()
        .Where(item=>item!=BrokerCapability.None && capability.HasFlag(item)).Select(item=>item.ToString()).ToArray();

    private static IResult Forbidden()=>Results.StatusCode(StatusCodes.Status403Forbidden);
    private static IResult Invalid()=>Results.BadRequest(new { error="Invalid broker metadata request." });
    private static IResult Conflict()=>Results.Conflict(new { error="Broker metadata conflict or version changed." });
    private static IResult Unavailable()=>Results.Json(new { error="Broker metadata SQL unavailable." },
        statusCode:StatusCodes.Status503ServiceUnavailable);
}
