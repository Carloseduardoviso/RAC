using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RAC.Infrastructure;
using RAC.Api;

namespace RAC.Api.Security;

public sealed class RacAgentAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    RacAgentCredentialStore credentials)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        var identity = Context.User.Identities.FirstOrDefault(i => i.IsAuthenticated && i.AuthenticationType == Scheme.Name);
        var agentId = identity?.FindFirst("rac_agent_id")?.Value;
        var route = (Context.GetEndpoint() as Microsoft.AspNetCore.Routing.RouteEndpoint)?.RoutePattern.RawText;
        Logger.LogWarning("Agent authorization denied: AgentId={AgentId} Route={Route} Method={Method}", agentId ?? "unknown", route ?? "unknown", Request.Method);
        return base.HandleForbiddenAsync(properties);
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var authorization = Request.Headers.Authorization;
        if (authorization.Count == 0) return AuthenticateResult.NoResult();
        if (authorization.Count != 1) return AuthenticateResult.Fail("Ambiguous agent authorization header.");
        var header = authorization[0] ?? "";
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
        }.Concat(RacAgentCompetencies.For(agent.Id, agent.Role)
            .Select(capability => new Claim("rac_agent_capability", capability))).ToArray();
        var identity = new ClaimsIdentity(claims, Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}

public static class RacAgentAuthentication
{
    public const string Scheme = "RacAgent";

    public sealed record IssueRequest(int LifetimeDays = 30);
    public sealed record HomologationRequest(int Minutes = 5);
    public sealed record EvaluationPolicyRequest(int? IntervalSeconds, int? RequiredGaps, DateTimeOffset? ExpectedRecordedUtc);
    public sealed record AgentDiagnosticRequest(string Token);

    public static IServiceCollection AddRacAgentAuthentication(this IServiceCollection services)
    {
        services.AddScoped<RacAgentCredentialStore>();
        services.AddScoped<RacOrganizationComputeBudgetStore>();
        services.AddScoped<RacOrganizationEvaluationPolicyStore>();
        services.AddScoped<RacAgentHomologationStore>();
        services.AddScoped<RacIndividualMemoryReader>();
        services.AddScoped<RacCollectiveMemoryReader>();
        services.AddScoped<RacCollectiveReviewBinding>();
        services.AddScoped<RacScientificEvidenceVerifier>();
        services.AddScoped<RacScientificAssessmentStore>();
        services.AddScoped<RacIndependentReviewerDeclarationStore>();
        services.AddScoped<RacHumanScientificReviewInspection>();
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, RacAgentAuthenticationHandler>(
            Scheme, _ => { });
        services.AddAuthorizationBuilder().AddPolicy("RacAgent", policy =>
        {
            policy.AddAuthenticationSchemes(Scheme);
            policy.RequireAuthenticatedUser();
            policy.RequireClaim("rac_agent_authenticated", "true");
        }).AddPolicy("RacAgentCoordination", policy => policy.AddAuthenticationSchemes(Scheme)
            .RequireAuthenticatedUser().RequireClaim("rac_agent_authenticated", "true")
            .RequireClaim("rac_agent_capability", RacAgentCompetencies.Coordination))
          .AddPolicy("RacAgentResearch", policy => policy.AddAuthenticationSchemes(Scheme)
            .RequireAuthenticatedUser().RequireClaim("rac_agent_authenticated", "true")
            .RequireClaim("rac_agent_capability", RacAgentCompetencies.Research))
          .AddPolicy("RacAgentRisk", policy => policy.AddAuthenticationSchemes(Scheme)
            .RequireAuthenticatedUser().RequireClaim("rac_agent_authenticated", "true")
            .RequireClaim("rac_agent_capability", RacAgentCompetencies.Risk))
          .AddPolicy("RacAgentEvidenceInspection", policy => policy.AddAuthenticationSchemes(Scheme)
            .RequireAuthenticatedUser().RequireClaim("rac_agent_authenticated", "true")
            .RequireClaim("rac_agent_capability", RacAgentCompetencies.EvidenceInspect));
        services.AddAuthorizationBuilder()
            .AddPolicy("RacAgentIndividualMemory", policy => policy.AddAuthenticationSchemes(Scheme)
                .RequireAuthenticatedUser().RequireClaim("rac_agent_authenticated", "true")
                .RequireClaim("rac_agent_capability", RacAgentCompetencies.IndividualMemoryRead))
            .AddPolicy("RacAgentCollectiveReview", policy => policy.AddAuthenticationSchemes(Scheme)
                .RequireAuthenticatedUser().RequireClaim("rac_agent_authenticated", "true")
                .RequireClaim("rac_agent_capability", RacAgentCompetencies.CollectiveReview))
            .AddPolicy("RacAgentScientificAssessment", policy => policy.AddAuthenticationSchemes(Scheme)
                .RequireAuthenticatedUser().RequireClaim("rac_agent_authenticated", "true")
                .RequireClaim("rac_agent_capability", RacAgentCompetencies.ScientificAssessment));
        return services;
    }

    public static IEndpointRouteBuilder MapRacAgentAuthentication(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapRacOrganizationSuccessionPreview();
        endpoints.MapRacOrganizationTransferPreview();
        endpoints.MapRacBrainDepartmentGraph();
        endpoints.MapRacUniversityCurriculum();
        endpoints.MapGet("/api/agents/me/coordination/review", async (HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var review = context.RequestServices.GetService<RacAnaRecentReview>();
            if (review is null) return Results.StatusCode(503);
            var result = await review.ReviewAsync(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(15), ct);
            return Results.Ok(new { result.Status, result.Reasons, result.EvidenceIds, TradingAuthorized = false });
        }).RequireAuthorization("RacAgentCoordination");

        endpoints.MapGet("/api/agents/me/risk/review", async (Guid rafaelTask, Guid samuelTask, Guid miguelTask, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var review = context.RequestServices.GetService<CarlosFinancialEvidenceService>();
            if (review is null) return Results.StatusCode(503);
            try
            {
                var result = await review.ReviewAsync(rafaelTask, samuelTask, miguelTask, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(15), ct);
                return Results.Ok(result);
            }
            catch (ArgumentException) { return Results.BadRequest(); }
        }).RequireAuthorization("RacAgentRisk");

        endpoints.MapGet("/api/admin/agents/activity", async (
            IDbContextFactory<RacDbContext> factory,
            HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            await using var db = await factory.CreateDbContextAsync(ct);
            var heartbeat = context.RequestServices.GetService<RacAgentHeartbeatMonitor>();
            var members = await db.OrganizationMembers.AsNoTracking().OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.Name, x.Role, x.State, x.ReportsTo, x.Asset }).ToListAsync(ct);
            var agents = new List<object>();
            foreach (var member in members)
            {
                var tasks = db.AgentTasks.AsNoTracking().Where(x => x.Specialist == member.Id);
                var counts = await tasks.GroupBy(x => x.Status)
                    .Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
                var lastTaskUtc = await tasks.MaxAsync(x => (DateTimeOffset?)x.UpdatedUtc, ct);
                var sent = db.AgentMessages.AsNoTracking().Where(x => x.Sender == member.Id);
                var lastMessageUtc = await sent.MaxAsync(x => (DateTimeOffset?)x.CreatedUtc, ct);
                agents.Add(new { member.Id, member.Name, member.Role, member.State, member.ReportsTo, member.Asset,
                    heartbeat = heartbeat?.Read(member.Id) ?? new RacAgentHeartbeatMonitor.Snapshot(
                        member.Id, "NOT_OBSERVED", null, null, 0, 0, null, false),
                    taskCounts = counts, lastTaskUtc, lastMessageUtc,
                    messagesSent = await sent.CountAsync(ct) });
            }
            return Results.Ok(new { agents, observedUtc = DateTimeOffset.UtcNow, tradingAuthorized = false });
        }).RequireAuthorization("RacWalletOwner");

        endpoints.MapGet("/api/admin/agents", async (
            IDbContextFactory<RacDbContext> factory, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            await using var db = await factory.CreateDbContextAsync(ct);
            var agents = await db.OrganizationMembers.AsNoTracking()
                .Where(x => x.Id == "ana" || x.Id == "rebeca" || x.Id == "carlos")
                .OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.Name, x.Role, x.State })
                .ToListAsync(ct);
            var credentials = await db.AgentCredentials.AsNoTracking()
                .Where(x => x.RevokedUtc == null && x.ExpiresUtc > DateTimeOffset.UtcNow)
                .Select(x => new { x.AgentId, x.Id, x.ExpiresUtc })
                .ToListAsync(ct);
            return Results.Ok(new
            {
                agents = agents.Select(x => new
                {
                    x.Id, x.Name, x.Role, x.State,
                    credentialId = credentials.FirstOrDefault(c => c.AgentId == x.Id)?.Id,
                    expiresUtc = credentials.FirstOrDefault(c => c.AgentId == x.Id)?.ExpiresUtc,
                    tradingAuthorized = false
                }),
                tradingAuthorized = false
            });
        }).RequireAuthorization("RacWalletOwner");

        // Read-only organizational metadata. An older deployed schema must not
        // be reported as an empty, newly configured registry.
        endpoints.MapGet("/api/admin/organization/departments", async (
            IDbContextFactory<RacDbContext> factory, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl="no-store";
            await using var db=await factory.CreateDbContextAsync(ct);
            var applied=await db.Database.GetAppliedMigrationsAsync(ct);
            if(!applied.Contains("20261222182415_OrganizationDepartmentRegistry",StringComparer.Ordinal))
                return Results.StatusCode(503);
            var data=await new RacOrganizationDepartmentStore(factory).ReadAsync(ct);
            return Results.Ok(data);
        }).RequireAuthorization("RacWalletOwner");

        endpoints.MapGet("/api/admin/organization/compute-budget", async (
            RacOrganizationComputeBudgetStore store, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl="no-store";
            return Results.Ok(new { approvedUnits=await store.ReadAsync(ct), tradingAuthorized=false });
        }).RequireAuthorization("RacWalletOwner");

        endpoints.MapPost("/api/admin/organization/compute-budget", async (
            ComputeBudgetRequest request, RacOrganizationComputeBudgetStore store, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl="no-store";
            if(!Guid.TryParse(context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value,out var ownerId) || ownerId==Guid.Empty)
                return Results.Unauthorized();
            if(request.ApprovedUnits is not long units) return Results.BadRequest(new { error="Budget required." });
            try
            {
                var changed=await store.SetAsync(units,request.ExpectedUnits,ownerId,ct);
                return Results.Ok(new { changed, approvedUnits=units, tradingAuthorized=false });
            }
            catch(ArgumentException ex) { return Results.BadRequest(new { error=ex.Message }); }
            catch(InvalidOperationException ex) { return Results.Conflict(new { error=ex.Message }); }
        }).RequireAuthorization("RacWalletOwner");

        // Owner-only temporal evaluation policy. Does not initiate hiring or trading.
        endpoints.MapGet("/api/admin/organization/evaluation-policy", async (
            RacOrganizationEvaluationPolicyStore store, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var policy = await store.ReadAsync(ct);
            return Results.Ok(new
            {
                configured = policy is not null,
                intervalSeconds = policy?.IntervalSeconds,
                requiredGaps = policy?.RequiredGaps,
                recordedUtc = (DateTimeOffset?)policy?.RecordedUtc,
                tradingAuthorized = false
            });
        }).RequireAuthorization("RacWalletOwner");

        endpoints.MapPost("/api/admin/organization/evaluation-policy", async (
            EvaluationPolicyRequest request, RacOrganizationEvaluationPolicyStore store,
            HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!Guid.TryParse(context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var ownerId)
                || ownerId == Guid.Empty)
                return Results.Unauthorized();
            if (request.IntervalSeconds is not int seconds || request.RequiredGaps is not int gaps)
                return Results.BadRequest(new { error = "Evaluation interval and gap count are required." });
            try
            {
                var changed = await store.SetAsync(seconds, gaps, request.ExpectedRecordedUtc, ownerId, ct);
                var policy = await store.ReadAsync(ct);
                return Results.Ok(new
                {
                    changed,
                    intervalSeconds = policy?.IntervalSeconds,
                    requiredGaps = policy?.RequiredGaps,
                    recordedUtc = (DateTimeOffset?)policy?.RecordedUtc,
                    tradingAuthorized = false
                });
            }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
        }).RequireAuthorization("RacWalletOwner");
        endpoints.MapPost("/api/admin/agents/{agentId}/diagnostics", async (
            string agentId, AgentDiagnosticRequest request, RacAgentCredentialStore credentials,
            RacIndividualMemoryReader memory, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (agentId is not ("ana" or "rebeca" or "carlos") ||
                string.IsNullOrWhiteSpace(request.Token) || request.Token.Length > 160)
                return Results.BadRequest(new { error = "Invalid diagnostic request." });
            var authenticated = await credentials.AuthenticateAsync(request.Token, ct);
            if (authenticated is null || authenticated.Id != agentId)
                return Results.Unauthorized();
            var expectedRole = agentId switch
            {
                "ana" => "COORDINATION",
                "rebeca" => "RESEARCH",
                "carlos" => "RISK",
                _ => ""
            };
            if (authenticated.Role != expectedRole)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            var snapshot = await memory.ReadSnapshotAsync(agentId, 100, ct);
            return Results.Ok(new
            {
                agentId = authenticated.Id,
                role = authenticated.Role,
                authenticated = true,
                memoryAccessible = true,
                messageCount = snapshot.Messages.Count,
                taskCount = snapshot.Tasks.Count,
                tradingAuthorized = false
            });
        }).RequireAuthorization("RacWalletOwner");

        endpoints.MapPost("/api/admin/agents/{agentId}/homologation/start", async (
            string agentId, HomologationRequest request, RacAgentHomologationStore store, CancellationToken ct) =>
        {
            try
            {
                var until = await store.StartAsync(agentId, request.Minutes, ct);
                return Results.Ok(new { agentId, state = "ACTIVE", expiresUtc = until, tradingAuthorized = false });
            }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
        }).RequireAuthorization("RacWalletOwner");

        endpoints.MapPost("/api/admin/agents/{agentId}/homologation/stop", async (
            string agentId, RacAgentHomologationStore store, CancellationToken ct) =>
        {
            var stopped = await store.StopAsync(agentId, ct);
            return stopped ? Results.Ok(new { agentId, state = "REGISTERED", tradingAuthorized = false })
                : Results.Conflict(new { error = "No active homologation lease for agent." });
        }).RequireAuthorization("RacWalletOwner");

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

        endpoints.MapGet("/api/agents/me/permissions", (ClaimsPrincipal agent) =>
        {
            var id = agent.FindFirstValue("rac_agent_id");
            var role = agent.FindFirstValue(ClaimTypes.Role);
            var capabilities = RacAgentCompetencies.For(id, role);
            return Results.Ok(new
            {
                agentId = id,
                role,
                capabilities,
                financialTrading = false,
                realOrders = false,
                testnetOrders = false,
                walletAdministration = false,
                credentialAdministration = false
            });
        }).RequireAuthorization("RacAgent");

        endpoints.MapGet("/api/agents/me/memory", ReadOwnMemoryAsync)
            .RequireAuthorization("RacAgentIndividualMemory");

        endpoints.MapGet("/api/agents/me/collective-review-queue", ReadCollectiveQueueAsync)
            .RequireAuthorization("RacAgentCollectiveReview");
        endpoints.MapPost("/api/agents/me/collective-bibliography/{memoryId:guid}", InspectCollectiveBibliographyAsync)
            .RequireAuthorization("RacAgentResearch");
        endpoints.MapPost("/api/agents/me/collective-replay/{memoryId:guid}", InspectCollectiveReplayAsync)
            .RequireAuthorization("RacAgentCollectiveReview");
        endpoints.MapPost("/api/agents/me/scientific-replay/{memoryId:guid}", InspectScientificReplayAsync).RequireAuthorization("RacAgentCollectiveReview");
        endpoints.MapPost("/api/agents/me/scientific-assessment/{memoryId:guid}", InspectScientificAssessmentAsync)
            .RequireAuthorization("RacAgentCollectiveReview");        endpoints.MapPost("/api/agents/me/scientific-assessments/{memoryId:guid}",RecordScientificAssessmentAsync)
            .RequireAuthorization("RacAgentScientificAssessment");
        endpoints.MapGet("/api/agents/me/human-scientific-review-packet/{memoryId:guid}",ReadHumanScientificReviewPacketAsync).RequireAuthorization("RacAgentCollectiveReview");
        endpoints.MapGet("/api/agents/me/independent-reviewer-declarations/{memoryId:guid}",ReadIndependentReviewerDeclarationsAsync).RequireAuthorization("RacAgentCollectiveReview");
        endpoints.MapPost("/api/agents/me/independent-reviewer-declarations/{memoryId:guid}",RecordIndependentReviewerDeclarationAsync).RequireAuthorization("RacAgentCollectiveReview");
        endpoints.MapGet("/api/agents/me/scientific-consensus/{memoryId:guid}",ReadScientificConsensusAsync).RequireAuthorization("RacAgentCollectiveReview");
        endpoints.MapGet("/api/agents/me/scientific-assessments/{memoryId:guid}",ReadScientificAssessmentsAsync)
            .RequireAuthorization("RacAgentCollectiveReview");
        endpoints.MapPost("/api/agents/me/collective-reviews/{memoryId:guid}", RequestCollectiveReviewAsync)
            .RequireAuthorization("RacAgentCollectiveReview");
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
    public static async Task<IResult> ReadCollectiveQueueAsync(
        ClaimsPrincipal agent, RacCollectiveMemoryReader reader, CancellationToken ct, int limit = 100)
    {
        var identities = agent.Identities.Where(i => i.IsAuthenticated && i.AuthenticationType == Scheme).ToArray();
        if (identities.Length != 1) return Results.Unauthorized();
        var identity = identities[0];
        var id = identity.FindFirst("rac_agent_id")?.Value;
        if (string.IsNullOrWhiteSpace(id) || identity.FindFirst("rac_agent_authenticated")?.Value != "true"
            || identity.FindFirst(ClaimTypes.NameIdentifier)?.Value != id) return Results.Unauthorized();
        var role = identity.FindFirst(ClaimTypes.Role)?.Value;
        if ((id, role) is not (("ana", "COORDINATION") or ("rebeca", "RESEARCH") or ("carlos", "RISK")))
            return Results.StatusCode(403);
        if (limit is < 1 or > 500) return Results.BadRequest(new { error = "Limit must be between 1 and 500." });
        try { return Results.Ok(await reader.ReadForActiveReviewAsync(id, limit, ct)); }
        catch (UnauthorizedAccessException) { return Results.StatusCode(403); }
    }
    public sealed record CollectiveReviewRequest(string EvidenceId, bool Approved);
    public static async Task<IResult> RequestCollectiveReviewAsync(Guid memoryId, CollectiveReviewRequest request,
        ClaimsPrincipal agent, RacCollectiveReviewBinding binding, CancellationToken ct)
    {
        var identities = agent.Identities.Where(i => i.IsAuthenticated && i.AuthenticationType == Scheme).ToArray();
        if (identities.Length != 1) return Results.Unauthorized();
        var identity = identities[0];
        var id = identity.FindFirst("rac_agent_id")?.Value;
        if (string.IsNullOrWhiteSpace(id) || identity.FindFirst("rac_agent_authenticated")?.Value != "true"
            || identity.FindFirst(ClaimTypes.NameIdentifier)?.Value != id) return Results.Unauthorized();
        if ((id, identity.FindFirst(ClaimTypes.Role)?.Value) is not (("ana", "COORDINATION") or ("rebeca", "RESEARCH") or ("carlos", "RISK")))
            return Results.StatusCode(403);
        if (memoryId == Guid.Empty || string.IsNullOrWhiteSpace(request.EvidenceId) || request.EvidenceId.Length > 128 || request.EvidenceId.Any(char.IsControl))
            return Results.BadRequest(new { error = "Invalid review request." });
        RAC.Application.RacCollectiveEvidenceClassification.Classification classification;
        try { classification = await binding.InspectBoundSourceAsync(memoryId, id, request.EvidenceId, ct); }
        catch (UnauthorizedAccessException) { return Results.StatusCode(403); }
        // Fail closed until trusted evidence is bound to this authenticated reviewer and memory.
        return Results.Conflict(new { memoryId, reviewerId = id, state = "EVIDENCE_NOT_VERIFIED", sourceBound = classification.SourceStatus == "SOURCE_EXISTS", classification, eligibleForResearchSharing = false, tradingAuthorized = false });
    }
    public sealed record CollectiveReplayRequest(string EvidenceId);
    private static readonly SemaphoreSlim ReplayGate = new(1,1);
    public static async Task<IResult> InspectCollectiveReplayAsync(Guid memoryId, CollectiveReplayRequest request,
        ClaimsPrincipal agent, RacCollectiveReviewBinding binding, CancellationToken ct)
    {
        var identities=agent.Identities.Where(i=>i.IsAuthenticated && i.AuthenticationType==Scheme).ToArray();
        if(identities.Length!=1) return Results.Unauthorized();
        var identity=identities[0];
        var id=identity.FindFirst("rac_agent_id")?.Value;
        if(string.IsNullOrWhiteSpace(id) || identity.FindFirst("rac_agent_authenticated")?.Value!="true" || identity.FindFirst(ClaimTypes.NameIdentifier)?.Value!=id)
            return Results.Unauthorized();
        if((id,identity.FindFirst(ClaimTypes.Role)?.Value) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK")))
            return Results.StatusCode(403);
        if(memoryId==Guid.Empty || string.IsNullOrWhiteSpace(request.EvidenceId) || request.EvidenceId.Length>128 || request.EvidenceId.Any(char.IsControl))
            return Results.BadRequest();
        if(!await ReplayGate.WaitAsync(0,ct)) return Results.StatusCode(429);
        try
        {
            var classification=await binding.InspectBoundPublicReplayAsync(memoryId,id,request.EvidenceId,ct);
            return Results.Ok(new {memoryId,reviewerId=id,classification,eligibleForResearchSharing=false,tradingAuthorized=false});
        }
        catch(UnauthorizedAccessException) { return Results.StatusCode(403); }
        finally { ReplayGate.Release(); }
    }
    public static async Task<IResult> InspectCollectiveBibliographyAsync(Guid memoryId, CollectiveReplayRequest request,
        ClaimsPrincipal agent, RacCollectiveReviewBinding binding, CancellationToken ct)
    {
        var identities=agent.Identities.Where(i=>i.IsAuthenticated && i.AuthenticationType==Scheme).ToArray();
        if(identities.Length!=1) return Results.Unauthorized();
        var identity=identities[0];
        var id=identity.FindFirst("rac_agent_id")?.Value;
        if(string.IsNullOrWhiteSpace(id) || identity.FindFirst("rac_agent_authenticated")?.Value!="true" || identity.FindFirst(ClaimTypes.NameIdentifier)?.Value!=id)
            return Results.Unauthorized();
        if((id,identity.FindFirst(ClaimTypes.Role)?.Value) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK")))
            return Results.StatusCode(403);
        if(memoryId==Guid.Empty || string.IsNullOrWhiteSpace(request.EvidenceId) || request.EvidenceId.Length>128 || request.EvidenceId.Any(char.IsControl))
            return Results.BadRequest();
        if(!await ReplayGate.WaitAsync(0,ct)) return Results.StatusCode(429);
        try
        {
            var diagnostic=await binding.InspectBoundPublicBibliographyAsync(memoryId,id,request.EvidenceId,ct);
            return Results.Ok(new {memoryId,reviewerId=id,diagnostic,eligibleForResearchSharing=false,tradingAuthorized=false});
        }
        catch(UnauthorizedAccessException) { return Results.StatusCode(403); }
        finally { ReplayGate.Release(); }
    }
    public sealed record ScientificAssessmentRequest(string EvidenceId,RAC.Application.RacScientificReviewChecklist.Assessment? Assessment);
    public static async Task<IResult> InspectScientificAssessmentAsync(Guid memoryId,ScientificAssessmentRequest request,
        ClaimsPrincipal agent,RacScientificEvidenceVerifier verifier,CancellationToken ct)
    {
        var identities=agent.Identities.Where(i=>i.IsAuthenticated && i.AuthenticationType==Scheme).ToArray();
        if(identities.Length!=1) return Results.Unauthorized();
        var identity=identities[0];
        var id=identity.FindFirst("rac_agent_id")?.Value;
        if(string.IsNullOrWhiteSpace(id) || identity.FindFirst("rac_agent_authenticated")?.Value!="true" || identity.FindFirst(ClaimTypes.NameIdentifier)?.Value!=id)
            return Results.Unauthorized();
        if((id,identity.FindFirst(ClaimTypes.Role)?.Value) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK")))
            return Results.StatusCode(403);
        if(memoryId==Guid.Empty || request.Assessment is null || string.IsNullOrWhiteSpace(request.EvidenceId) || request.EvidenceId.Length>128 || request.EvidenceId.Any(char.IsControl))
            return Results.BadRequest();
        try
        {
            var diagnostic=await verifier.InspectAsync(memoryId,id,request.EvidenceId,request.Assessment,ct);
            if(diagnostic.State=="SOURCE_NOT_BOUND") return Results.Conflict(new {state=diagnostic.State,diagnostic,eligibleForResearchSharing=false,tradingAuthorized=false});

            return Results.Ok(new {memoryId,reviewerId=id,diagnostic,eligibleForResearchSharing=false,tradingAuthorized=false});
        }
        catch(UnauthorizedAccessException) { return Results.StatusCode(403); }
    }
    public static async Task<IResult> ReadHumanScientificReviewPacketAsync(Guid memoryId,string evidenceId,ClaimsPrincipal agent,
        RacHumanScientificReviewInspection inspection,CancellationToken ct)
    {
        var identities=agent.Identities.Where(i=>i.IsAuthenticated && i.AuthenticationType==Scheme).ToArray();
        if(identities.Length!=1) return Results.Unauthorized();
        var identity=identities[0];
        var id=identity.FindFirst("rac_agent_id")?.Value;
        if(string.IsNullOrWhiteSpace(id) || identity.FindFirst("rac_agent_authenticated")?.Value!="true" || identity.FindFirst(ClaimTypes.NameIdentifier)?.Value!=id)
            return Results.Unauthorized();
        if((id,identity.FindFirst(ClaimTypes.Role)?.Value) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK"))) return Results.StatusCode(403);
        if(memoryId==Guid.Empty || string.IsNullOrWhiteSpace(evidenceId) || evidenceId.Length>128 || evidenceId.Any(char.IsControl)) return Results.BadRequest();
        try
        {
            var packet=await inspection.PrepareAsync(memoryId,id,evidenceId,ct);
            return packet is null ? Results.Conflict(new {state="SOURCE_NOT_BOUND",sharingAuthorized=false,tradingAuthorized=false}) : Results.Ok(packet);
        }
        catch(UnauthorizedAccessException) { return Results.StatusCode(403); }
    }
    public static async Task<IResult> ReadIndependentReviewerDeclarationsAsync(Guid memoryId,ClaimsPrincipal agent,
        RacIndependentReviewerDeclarationStore store,CancellationToken ct,int limit=100)
    {
        var identities=agent.Identities.Where(i=>i.IsAuthenticated && i.AuthenticationType==Scheme).ToArray();
        if(identities.Length!=1) return Results.Unauthorized();
        var identity=identities[0];
        var id=identity.FindFirst("rac_agent_id")?.Value;
        if(string.IsNullOrWhiteSpace(id) || identity.FindFirst("rac_agent_authenticated")?.Value!="true" || identity.FindFirst(ClaimTypes.NameIdentifier)?.Value!=id)
            return Results.Unauthorized();
        if((id,identity.FindFirst(ClaimTypes.Role)?.Value) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK"))) return Results.StatusCode(403);
        if(memoryId==Guid.Empty || limit is <1 or >500) return Results.BadRequest();
        try { return Results.Ok(await store.ReadAsync(memoryId,id,limit,ct)); }
        catch(UnauthorizedAccessException) { return Results.StatusCode(403); }
    }
    public sealed record IndependentReviewerDeclarationRequest(string EvidenceId,RAC.Application.RacIndependentReviewerScreening.Declaration? Declaration);
    public static async Task<IResult> RecordIndependentReviewerDeclarationAsync(Guid memoryId,IndependentReviewerDeclarationRequest request,ClaimsPrincipal agent,
        RacCollectiveReviewBinding binding,RacIndependentReviewerDeclarationStore store,CancellationToken ct)
    {
        var identities=agent.Identities.Where(i=>i.IsAuthenticated && i.AuthenticationType==Scheme).ToArray();
        if(identities.Length!=1) return Results.Unauthorized();
        var identity=identities[0];
        var id=identity.FindFirst("rac_agent_id")?.Value;
        if(string.IsNullOrWhiteSpace(id) || identity.FindFirst("rac_agent_authenticated")?.Value!="true" || identity.FindFirst(ClaimTypes.NameIdentifier)?.Value!=id)
            return Results.Unauthorized();
        if((id,identity.FindFirst(ClaimTypes.Role)?.Value) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK")))
            return Results.StatusCode(403);
        if(memoryId==Guid.Empty || request.Declaration is null || string.IsNullOrWhiteSpace(request.EvidenceId) || request.EvidenceId.Length>128 || request.EvidenceId.Any(char.IsControl)) return Results.BadRequest();
        try
        {
            var source=await binding.ResolveAsync(memoryId,id,request.EvidenceId,ct);
            if(source is null) return Results.Conflict(new {state="SOURCE_NOT_BOUND",sharingAuthorized=false,tradingAuthorized=false});
            var receipt=await store.RecordAsync(source,request.Declaration,ct);
            return Results.Json(receipt,statusCode:201);
        }
        catch(UnauthorizedAccessException) { return Results.StatusCode(403); }
        catch(ArgumentException) { return Results.BadRequest(); }
        catch(InvalidOperationException) { return Results.Conflict(new {state="SOURCE_NOT_BOUND",sharingAuthorized=false,tradingAuthorized=false}); }
    }
    public static async Task<IResult> ReadScientificConsensusAsync(Guid memoryId,string evidenceId,ClaimsPrincipal agent,
        RacScientificAssessmentStore store,CancellationToken ct)
    {
        var identities=agent.Identities.Where(i=>i.IsAuthenticated && i.AuthenticationType==Scheme).ToArray();
        if(identities.Length!=1) return Results.Unauthorized();
        var identity=identities[0];
        var id=identity.FindFirst("rac_agent_id")?.Value;
        if(string.IsNullOrWhiteSpace(id) || identity.FindFirst("rac_agent_authenticated")?.Value!="true" || identity.FindFirst(ClaimTypes.NameIdentifier)?.Value!=id)
            return Results.Unauthorized();
        if((id,identity.FindFirst(ClaimTypes.Role)?.Value) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK")))
            return Results.StatusCode(403);
        if(memoryId==Guid.Empty || string.IsNullOrWhiteSpace(evidenceId) || evidenceId.Length>128 || evidenceId.Any(char.IsControl)) return Results.BadRequest();
        try
        {
            var consensus=await store.InspectConsensusAsync(memoryId,id,evidenceId,ct);
            return consensus is null ? Results.Conflict(new {state="SOURCE_NOT_BOUND",scientificValidated=false,sharingAuthorized=false,tradingAuthorized=false}) : Results.Ok(consensus);
        }
        catch(UnauthorizedAccessException) { return Results.StatusCode(403); }
    }
    public static async Task<IResult> ReadScientificAssessmentsAsync(Guid memoryId,ClaimsPrincipal agent,
        RacScientificAssessmentStore store,CancellationToken ct,int limit=100)
    {
        var identities=agent.Identities.Where(i=>i.IsAuthenticated && i.AuthenticationType==Scheme).ToArray();
        if(identities.Length!=1) return Results.Unauthorized();
        var identity=identities[0];
        var id=identity.FindFirst("rac_agent_id")?.Value;
        if(string.IsNullOrWhiteSpace(id) || identity.FindFirst("rac_agent_authenticated")?.Value!="true" || identity.FindFirst(ClaimTypes.NameIdentifier)?.Value!=id)
            return Results.Unauthorized();
        if((id,identity.FindFirst(ClaimTypes.Role)?.Value) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK")))
            return Results.StatusCode(403);
        if(memoryId==Guid.Empty || limit is < 1 or > 500) return Results.BadRequest();
        try
        {
            var records=await store.ReadAsync(memoryId,id,limit,ct);
            return Results.Ok(new {memoryId,reviewerId=id,records,scientificValidated=false,eligibleForResearchSharing=false,tradingAuthorized=false});
        }
        catch(UnauthorizedAccessException) { return Results.StatusCode(403); }
    }
    public static async Task<IResult> RecordScientificAssessmentAsync(Guid memoryId,ScientificAssessmentRequest request,
        ClaimsPrincipal agent,RacCollectiveReviewBinding binding,RacScientificEvidenceVerifier verifier,
        RacScientificAssessmentStore store,CancellationToken ct)
    {
        var identities=agent.Identities.Where(i=>i.IsAuthenticated && i.AuthenticationType==Scheme).ToArray();
        if(identities.Length!=1) return Results.Unauthorized();
        var identity=identities[0];
        var id=identity.FindFirst("rac_agent_id")?.Value;
        if(string.IsNullOrWhiteSpace(id) || identity.FindFirst("rac_agent_authenticated")?.Value!="true" || identity.FindFirst(ClaimTypes.NameIdentifier)?.Value!=id)
            return Results.Unauthorized();
        if((id,identity.FindFirst(ClaimTypes.Role)?.Value) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK")))
            return Results.StatusCode(403);
        if(memoryId==Guid.Empty || request.Assessment is null || string.IsNullOrWhiteSpace(request.EvidenceId) ||
            request.EvidenceId.Length>128 || request.EvidenceId.Any(char.IsControl))
            return Results.BadRequest();

        try
        {
            var before=await binding.ResolveAsync(memoryId,id,request.EvidenceId,ct);
            if(before is null) return Results.Conflict(new {state="SOURCE_NOT_BOUND",scientificValidated=false,eligibleForResearchSharing=false,tradingAuthorized=false});
            var diagnostic=await verifier.InspectAsync(memoryId,id,request.EvidenceId,request.Assessment,ct);
            var after=await binding.ResolveAsync(memoryId,id,request.EvidenceId,ct);
            if(before!=after || diagnostic.Criteria.SingleOrDefault(x=>x.Name=="SOURCE_BINDING")?.Status!="BOUND")
                return Results.Conflict(new {state="SOURCE_CHANGED_OR_NOT_BOUND",diagnostic,scientificValidated=false,eligibleForResearchSharing=false,tradingAuthorized=false});
            var recorded=await store.RecordAsync(before,request.Assessment,diagnostic.State,ct);
            return Results.Created($"/api/agents/me/scientific-assessments/{memoryId}/{recorded.Id}",
                new {recorded.Id,recorded.MemoryId,recorded.ReviewerId,recorded.EvidenceId,recorded.SourceSha256,
                    recorded.AssessmentStatus,recorded.RecordedUtc,recorded.ScientificValidated,
                    eligibleForResearchSharing=recorded.SharingAuthorized,tradingAuthorized=recorded.TradingAuthorized});
        }
        catch(UnauthorizedAccessException) { return Results.StatusCode(403); }
        catch(InvalidOperationException) { return Results.Conflict(new {state="SOURCE_CHANGED_OR_NOT_BOUND",scientificValidated=false,eligibleForResearchSharing=false,tradingAuthorized=false}); }
    }
    public static async Task<IResult> InspectScientificReplayAsync(Guid memoryId,ScientificAssessmentRequest request,
        ClaimsPrincipal agent,RacScientificEvidenceVerifier verifier,CancellationToken ct)
    {
        var identities=agent.Identities.Where(i=>i.IsAuthenticated && i.AuthenticationType==Scheme).ToArray();
        if(identities.Length!=1) return Results.Unauthorized();
        var identity=identities[0];
        var id=identity.FindFirst("rac_agent_id")?.Value;
        if(string.IsNullOrWhiteSpace(id) || identity.FindFirst("rac_agent_authenticated")?.Value!="true" || identity.FindFirst(ClaimTypes.NameIdentifier)?.Value!=id)
            return Results.Unauthorized();
        if((id,identity.FindFirst(ClaimTypes.Role)?.Value) is not (("ana","COORDINATION") or ("rebeca","RESEARCH") or ("carlos","RISK")))
            return Results.StatusCode(403);
        if(memoryId==Guid.Empty || request.Assessment is null || string.IsNullOrWhiteSpace(request.EvidenceId) || request.EvidenceId.Length>128 || request.EvidenceId.Any(char.IsControl))
            return Results.BadRequest();
        if(!await ReplayGate.WaitAsync(0,ct)) return Results.StatusCode(429);
        try
        {
            var diagnostic=await verifier.InspectPublicReplayAsync(memoryId,id,request.EvidenceId,request.Assessment,ct);
            if(diagnostic.Assessment.State=="SOURCE_NOT_BOUND") return Results.Conflict(new {state=diagnostic.Assessment.State,diagnostic,eligibleForResearchSharing=false,tradingAuthorized=false});

            return Results.Ok(new {memoryId,reviewerId=id,diagnostic,eligibleForResearchSharing=false,tradingAuthorized=false});
        }
        catch(UnauthorizedAccessException) { return Results.StatusCode(403); }
        finally { ReplayGate.Release(); }
    }
}

public sealed record ComputeBudgetRequest(long? ApprovedUnits, long? ExpectedUnits);
