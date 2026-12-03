using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RAC.Infrastructure;

namespace RAC.Api.Security;

public sealed class RacAgentAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    RacAgentCredentialStore credentials)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var token = header["Bearer ".Length..].Trim();
        var agent = await credentials.AuthenticateAsync(token, Context.RequestAborted);
        if (agent is null) return AuthenticateResult.Fail("Invalid, expired, revoked, or inactive agent credential.");

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, agent.Id),
            new Claim(ClaimTypes.Name, agent.Name),
            new Claim(ClaimTypes.Role, agent.Role),
            new Claim("rac_agent_id", agent.Id),
            new Claim("rac_agent_authenticated", "true")
        };
        var identity = new ClaimsIdentity(claims, Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}

public static class RacAgentAuthentication
{
    public const string Scheme = "RacAgent";

    public sealed record IssueRequest(int LifetimeDays = 30);

    public static IServiceCollection AddRacAgentAuthentication(this IServiceCollection services)
    {
        services.AddScoped<RacAgentCredentialStore>();
        services.AddScoped<RacIndividualMemoryReader>();
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, RacAgentAuthenticationHandler>(
            Scheme, _ => { });
        services.AddAuthorizationBuilder().AddPolicy("RacAgent", policy =>
        {
            policy.AddAuthenticationSchemes(Scheme);
            policy.RequireAuthenticatedUser();
            policy.RequireClaim("rac_agent_authenticated", "true");
        });
        return services;
    }

    public static IEndpointRouteBuilder MapRacAgentAuthentication(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/agents/{agentId}/credentials", async (
            string agentId, IssueRequest request, RacAgentCredentialStore store, CancellationToken ct) =>
        {
            try
            {
                var issued = await store.IssueAsync(agentId, request.LifetimeDays, ct);
                return Results.Ok(new
                {
                    issued.Id, issued.AgentId, issued.Token,
                    issued.CreatedUtc, issued.ExpiresUtc,
                    warning = "Copy this token now. It is displayed only once and cannot be recovered."
                });
            }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
        }).RequireAuthorization("RacWalletOwner");

        endpoints.MapDelete("/api/agents/{agentId}/credentials/{credentialId:guid}", async (
            string agentId, Guid credentialId, RacAgentCredentialStore store, CancellationToken ct) =>
        {
            var revoked = await store.RevokeAsync(agentId, credentialId, ct);
            return revoked ? Results.NoContent() : Results.NotFound();
        }).RequireAuthorization("RacWalletOwner");

        endpoints.MapGet("/api/agents/me", (ClaimsPrincipal agent) => Results.Ok(new
        {
            agentId = agent.FindFirstValue("rac_agent_id"),
            name = agent.Identity?.Name,
            role = agent.FindFirstValue(ClaimTypes.Role),
            authenticated = true,
            tradingAuthorized = false
        })).RequireAuthorization("RacAgent");

        endpoints.MapGet("/api/agents/me/memory", ReadOwnMemoryAsync)
            .RequireAuthorization("RacAgent");

        return endpoints;
    }
    public static async Task<IResult> ReadOwnMemoryAsync(
        ClaimsPrincipal agent, RacIndividualMemoryReader reader, CancellationToken ct, int limit = 100)
    {
        var identity = agent.Identities.SingleOrDefault(i => i.IsAuthenticated && i.AuthenticationType == Scheme);
        var id = identity?.FindFirst("rac_agent_id")?.Value;
        if (string.IsNullOrWhiteSpace(id) || identity?.FindFirst("rac_agent_authenticated")?.Value != "true"
            || identity.FindFirst(ClaimTypes.NameIdentifier)?.Value != id)
            return Results.Unauthorized();
        if (limit is < 1 or > 500) return Results.BadRequest(new { error = "Limit must be between 1 and 500." });
        return Results.Ok(await reader.ReadSnapshotAsync(id, limit, ct));
    }
}
