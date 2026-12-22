using System.Security.Claims;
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
            var rows=await store.ListAsync(owner,ct);
            return Results.Ok(new { accounts=rows.Select(Response).ToArray(), tradingAuthorized=false });
        }
        catch (ArgumentException) { return Conflict(); }
        catch (Exception ex) when(ex is SqlException or DbUpdateException) { return Unavailable(); }
    }

    private static IResult Providers(HttpContext http,BrokerAccountDirectoryPolicy policy)
    {
        if (!TryOwner(http,out _)) return Results.Unauthorized();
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

    private static async Task<IResult> GetAsync(Guid accountId,string provider,string environment,
        HttpContext http,BrokerAccountMetadataStore store,CancellationToken ct)
    {
        if (!TryOwner(http,out var owner)) return Results.Unauthorized();
        if (!TryScope(accountId,provider,environment,out var scope)) return Invalid();
        try
        {
            var row=await store.GetAsync(owner,scope!,ct);
            return row is null?Results.NotFound():Results.Ok(Response(row));
        }
        catch (ArgumentException) { return Conflict(); }
        catch (Exception ex) when(ex is SqlException or DbUpdateException) { return Unavailable(); }
    }

    private static async Task<IResult> PublicFeedStatusAsync(Guid accountId,string provider,string environment,
        HttpContext http,BrokerAccountMetadataStore store,BrokerAccountDirectoryPolicy policy,
        IDbContextFactory<RacDbContext> factory,CancellationToken ct)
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
            var row=await store.GetAsync(owner,scope!,ct);
            if (row is null)return Results.NotFound();
            var enabled=scope!.Provider=="BINANCE"&&scope.Environment==BrokerEnvironment.Paper&&
                row.Profile.State==BrokerAccountState.PaperPublicReadEnabled&&policy.Providers.Any(p=>
                    p.Provider==scope.Provider&&p.Environment==scope.Environment&&
                    p.RegisteredCapabilities.HasFlag(BrokerCapability.PublicReferenceQuotes));
            var assessment=BrokerPublicFeedStatusAssessment.NotEnabled();
            if(enabled)
            {
                // Read the bounded existing global reference cache only; never RefreshAsync or an adapter.
                await using var db=await factory.CreateDbContextAsync(ct);
                var quotes=await db.MarketQuotes.AsNoTracking().Take(RacMarketSymbols.Supported.Length+1).ToArrayAsync(ct);
                var health=http.RequestServices.GetService<RacMarketDataService>()?.Health;
                assessment=BrokerPublicFeedStatusAssessment.Evaluate(quotes,health,DateTimeOffset.UtcNow);
            }
            return Results.Ok(new
            {
                accountId,provider,environment,assessment.Status,assessment.QuoteCount,
                assessment.ExpectedQuoteCount,assessment.ObservedUtc,
                diagnosticScope=BrokerPublicFeedStatusAssessment.DiagnosticScope,
                assessment.PrivateConnectionVerified,assessment.TradingAuthorized
            });
        }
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
            var row=await store.RegisterAsync(owner,scope!,request.DisplayName,request.ReferenceCurrency,ct);
            return Results.Created($"{Path}/{row.Profile.Scope.AccountId:D}/{row.Profile.Scope.Provider}/{EnvironmentName(row.Profile.Scope.Environment)}",
                Response(row));
        }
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
            // Missing and cross-owner/scope accounts share the same non-disclosing response.
            if (await store.GetAsync(owner,scope!,ct) is null) return Results.NotFound();
            var row=await store.UpdateAsync(owner,scope!,version!,request.DisplayName,request.ReferenceCurrency,state,ct);
            return Results.Ok(Response(row));
        }
        catch (ArgumentException) { return Invalid(); }
        catch (InvalidOperationException) { return Conflict(); }
        catch (Exception ex) when(ex is SqlException or DbUpdateException) { return Unavailable(); }
    }

    private static bool TryOwner(HttpContext http,out Guid ownerId)
    {
        ownerId=Guid.Empty;
        var identities=http.User.Identities.Where(i=>i.IsAuthenticated &&
            i.AuthenticationType==RacAuthentication.Scheme).ToArray();
        if (identities.Length!=1) return false;
        var identifiers=identities[0].FindAll(ClaimTypes.NameIdentifier).ToArray();
        var roles=identities[0].FindAll(ClaimTypes.Role).ToArray();
        // RacAuthentication validates the signed ticket against enabled RAC user and
        // active persisted session. Never obtain the owner from the request body/query/header.
        return identifiers.Length==1 && roles.Length==1 &&
            roles[0].Value==RacRoles.Administrator &&
            Guid.TryParseExact(identifiers[0].Value,"D",out ownerId) && ownerId!=Guid.Empty;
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

    private static IResult Invalid()=>Results.BadRequest(new { error="Invalid broker metadata request." });
    private static IResult Conflict()=>Results.Conflict(new { error="Broker metadata conflict or version changed." });
    private static IResult Unavailable()=>Results.Json(new { error="Broker metadata SQL unavailable." },
        statusCode:StatusCodes.Status503ServiceUnavailable);
}
