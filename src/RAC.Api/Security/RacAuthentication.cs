using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api.Security;

public sealed record RacLoginRequest(string UserName, string Password);
public sealed record RacRiskReviewRequest(string Justification);

public static class RacAuthentication
{
    public const string Scheme = "RacSession";
    public const string CsrfHeader = "X-RAC-CSRF";
    private const string PasswordVersionClaim = "rac:password-version";
    private const string SessionIdClaim = "rac:session-id";

    // A salted Identity password hash changes on password rotation or rehash.
    // Only its SHA-256 fingerprint is placed inside the protected session ticket.
    private static byte[] PasswordVersion(string passwordHash) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash));

    internal static bool MatchesPasswordVersion(ClaimsPrincipal? principal, string passwordHash)
    {
        var claim = principal?.FindFirstValue(PasswordVersionClaim);
        if (claim is null || claim.Length != 44)
            return false;
        Span<byte> supplied = stackalloc byte[32];
        return Convert.TryFromBase64String(claim, supplied, out var written) &&
            written == supplied.Length &&
            CryptographicOperations.FixedTimeEquals(supplied, PasswordVersion(passwordHash));
    }

    public static IServiceCollection AddRacAuthentication(this IServiceCollection services, bool development)
    {
        services.AddSingleton<IPasswordHasher<RacUser>, PasswordHasher<RacUser>>();
        services.AddScoped<RacHumanScientificDecisionStore>();
        services.AddAuthentication(Scheme).AddCookie(Scheme, options =>
        {
            options.Cookie.Name = "RAC.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.Path = "/";
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.Events.OnRedirectToLogin = ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
            options.Events.OnValidatePrincipal = async ctx =>
            {
                var id = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                if (!Guid.TryParse(id, out var userId) ||
                    !Guid.TryParse(ctx.Principal?.FindFirstValue(SessionIdClaim), out var sessionId))
                {
                    ctx.RejectPrincipal();
                    return;
                }
                var factory = ctx.HttpContext.RequestServices.GetRequiredService<IDbContextFactory<RacDbContext>>();
                await using var db = await factory.CreateDbContextAsync(ctx.HttpContext.RequestAborted);
                var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ctx.HttpContext.RequestAborted);
                if (user is null || !user.Enabled ||
                    user.Role != ctx.Principal?.FindFirstValue(ClaimTypes.Role) ||
                    user.UserName != ctx.Principal?.Identity?.Name ||
                    !MatchesPasswordVersion(ctx.Principal, user.PasswordHash))
                {
                    ctx.RejectPrincipal();
                    return;
                }

                var now = DateTimeOffset.UtcNow;
                if (!await db.UserSessions.AnyAsync(s => s.Id == sessionId && s.UserId == userId &&
                    s.ExpiresUtc > now, ctx.HttpContext.RequestAborted))
                    ctx.RejectPrincipal();
            };
        });

        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(new AuthorizationPolicyBuilder(Scheme)
                .RequireAuthenticatedUser().Build())
            // Registered routes must declare a policy or AllowAnonymous explicitly.
            // Unmatched requests continue to routing so they can still return 404.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder(Scheme)
                .RequireAssertion(context => context.Resource is HttpContext http &&
                    http.GetEndpoint() is null)
                .Build())
            .AddPolicy("RacHumanScientificReviewer", p => p.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser().RequireRole(RacRoles.Administrator,RacRoles.RiskReviewer))
            .AddPolicy(RacImprovementDecisionEndpoints.Policy, p => p.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser().RequireRole(RacRoles.Administrator, RacRoles.RiskReviewer))
            .AddPolicy("RacOperator", p => p.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser()
                .RequireRole(RacRoles.Administrator, RacRoles.Operator))
            .AddPolicy("RacRiskReviewer", p => p.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser()
                .RequireRole(RacRoles.Administrator, RacRoles.RiskReviewer))
            .AddPolicy("RacWalletOwner", p => p.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser()
                .RequireRole(RacRoles.Administrator));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("RacLogin", context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 6,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));
        });
        return services;
    }

    public static IApplicationBuilder UseRacSecurity(this WebApplication app)
    {
        app.UseRouting();
        app.UseRacBrainGraphBoundary();
        app.UseRacUniversityBoundary();
        app.UseRacLocalModelDraftBoundary();
        app.UseRacLocalChecklistQueueDiagnosticBoundary();
        RacAnaLocalChecklistEndpoints.UseSessionBoundary(app);
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();

        app.Use(async (context, next) =>
        {
            var method = context.Request.Method;
            var safeMethod = HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);
            var csrf = context.Request.Headers[CsrfHeader];
            // Unknown or newly introduced methods are unsafe by default. Reject repeated/ambiguous headers.
            if (!safeMethod && (csrf.Count != 1 || !string.Equals(csrf[0], "1", StringComparison.Ordinal)))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            await next(context);
        });
        return app;
    }

    public static IEndpointRouteBuilder MapRacAuthentication(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/research/human-scientific-queue",ListHumanScientificReviewsAsync).RequireAuthorization("RacHumanScientificReviewer");
        endpoints.MapGet("/api/research/human-scientific-review/{memoryId:guid}",ReadHumanScientificReviewAsync).RequireAuthorization("RacHumanScientificReviewer");
        endpoints.MapPost("/api/research/human-scientific-decisions/{memoryId:guid}",RecordHumanScientificDecisionAsync).RequireAuthorization("RacHumanScientificReviewer");
        endpoints.MapGet("/api/auth/me", (ClaimsPrincipal user) => Results.Ok(new
        {
            userName = user.Identity?.Name,
            role = user.FindFirstValue(ClaimTypes.Role),
            canControl = user.IsInRole(RacRoles.Administrator) || user.IsInRole(RacRoles.Operator),
            canReview = user.IsInRole(RacRoles.Administrator) || user.IsInRole(RacRoles.RiskReviewer),
            canViewWallet = user.IsInRole(RacRoles.Administrator)
        })).RequireAuthorization();

        endpoints.MapPost("/api/auth/login", LoginAsync).AllowAnonymous().RequireRateLimiting("RacLogin");
        endpoints.MapPost("/api/auth/logout", async (HttpContext ctx,
            IDbContextFactory<RacDbContext> database, CancellationToken ct) =>
        {
            if (!Guid.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
                !Guid.TryParse(ctx.User.FindFirstValue(SessionIdClaim), out var sessionId))
                return Results.Unauthorized();

            // Revoke on the server before clearing the browser cookie. Missing rows are
            // already revoked; the predicate prevents invalidating another user's session.
            await using var db = await database.CreateDbContextAsync(ct);
            await db.UserSessions.Where(s => s.Id == sessionId && s.UserId == userId)
                .ExecuteDeleteAsync(ct);
            await ctx.SignOutAsync(Scheme);
            return Results.Ok(new { authenticated = false });
        }).RequireAuthorization();
        return endpoints;
    }

    public static async Task<IResult> ListHumanScientificReviewsAsync(HttpContext context,RacHumanScientificDecisionStore store,CancellationToken ct)
    {
        var identities=context.User.Identities.Where(i=>i.IsAuthenticated && i.AuthenticationType==Scheme).ToArray();
        if(identities.Length!=1 || context.User.Identities.Count(i=>i.IsAuthenticated)!=1) return Results.Unauthorized();
        var identity=identities[0];
        if(!Guid.TryParse(identity.FindFirst(ClaimTypes.NameIdentifier)?.Value,out var userId)) return Results.Unauthorized();
        if(identity.FindFirst(ClaimTypes.Role)?.Value is not (RacRoles.Administrator or RacRoles.RiskReviewer)) return Results.StatusCode(403);
        context.Response.Headers.CacheControl="no-store";
        try { return Results.Ok(await store.ListAsync(userId,100,ct)); }
        catch(UnauthorizedAccessException) { return Results.StatusCode(403); }
    }

    public static async Task<IResult> ReadHumanScientificReviewAsync(Guid memoryId,string evidenceId,HttpContext context,RacHumanScientificDecisionStore store,CancellationToken ct)
    {
        var identities=context.User.Identities.Where(i=>i.IsAuthenticated && i.AuthenticationType==Scheme).ToArray();
        if(identities.Length!=1 || context.User.Identities.Count(i=>i.IsAuthenticated)!=1) return Results.Unauthorized();
        var identity=identities[0];
        if(!Guid.TryParse(identity.FindFirst(ClaimTypes.NameIdentifier)?.Value,out var userId)) return Results.Unauthorized();
        if(identity.FindFirst(ClaimTypes.Role)?.Value is not (RacRoles.Administrator or RacRoles.RiskReviewer)) return Results.StatusCode(403);
        if(memoryId==Guid.Empty || string.IsNullOrWhiteSpace(evidenceId) || evidenceId.Length>128 || evidenceId.Any(char.IsControl)) return Results.BadRequest();
        context.Response.Headers.CacheControl="no-store";
        try
        {
            var details=await store.ReadAsync(memoryId,evidenceId,userId,ct);
            return details is null ? Results.NotFound() : Results.Ok(details);
        }
        catch(UnauthorizedAccessException) { return Results.StatusCode(403); }
    }

    public sealed record HumanScientificDecisionRequest(string EvidenceId,RAC.Application.RacHumanScientificDecision.Request? Decision);
    public static async Task<IResult> RecordHumanScientificDecisionAsync(Guid memoryId,HumanScientificDecisionRequest request,HttpContext context,RacHumanScientificDecisionStore store,CancellationToken ct)
    {
        var identities=context.User.Identities.Where(i=>i.IsAuthenticated && i.AuthenticationType==Scheme).ToArray();
        if(identities.Length!=1 || context.User.Identities.Count(i=>i.IsAuthenticated)!=1) return Results.Unauthorized();
        var identity=identities[0];
        if(!Guid.TryParse(identity.FindFirst(ClaimTypes.NameIdentifier)?.Value,out var userId)) return Results.Unauthorized();
        if(identity.FindFirst(ClaimTypes.Role)?.Value is not (RacRoles.Administrator or RacRoles.RiskReviewer)) return Results.StatusCode(403);
        if(!string.Equals(context.Request.Headers[CsrfHeader],"1",StringComparison.Ordinal)) return Results.StatusCode(403);
        if(memoryId==Guid.Empty || request.Decision is null || string.IsNullOrWhiteSpace(request.EvidenceId) || request.EvidenceId.Length>128 || request.EvidenceId.Any(char.IsControl)) return Results.BadRequest();
        var result=await store.RecordAsync(memoryId,request.EvidenceId,request.Decision,userId.ToString("D"),true,ct);
        return result.State switch {
            "HUMAN_AUTHORIZATION_REQUIRED"=>Results.StatusCode(403),
            "INVALID_DECISION"=>Results.BadRequest(result),
            "HUMAN_REJECTION_RECORDED" or "HUMAN_REVIEW_ACCEPTANCE_RECORDED"=>Results.Json(result,statusCode:201),
            _=>Results.Conflict(result)
        };
    }
    private static async Task<IResult> LoginAsync(
        RacLoginRequest request,
        HttpContext context,
        IDbContextFactory<RacDbContext> database,
        IPasswordHasher<RacUser> passwords,
        CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.UserName) || request.UserName.Length > 80 ||
            string.IsNullOrEmpty(request.Password) || request.Password.Length > 1024)
            return Results.Unauthorized();

        await using var db = await database.CreateDbContextAsync(ct);
        var normalized = request.UserName.Trim().ToUpperInvariant();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.NormalizedUserName == normalized, ct);
        if (user is null || !user.Enabled || user.LockedUntilUtc > DateTimeOffset.UtcNow)
            return Results.Unauthorized();

        var verification = passwords.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        var now = DateTimeOffset.UtcNow;
        var lockUntil = now.AddMinutes(15);
        // Count from the database's current value, not from the authentication snapshot.
        // A concurrent password, role, account or lock change must not be overwritten.
        var eligible = db.Users.Where(u => u.Id == user.Id && u.Enabled &&
            u.UserName == user.UserName && u.Role == user.Role &&
            u.PasswordHash == user.PasswordHash &&
            (u.LockedUntilUtc == null || u.LockedUntilUtc <= now));
        if (verification == PasswordVerificationResult.Failed)
        {
            await eligible.ExecuteUpdateAsync(update => update
                .SetProperty(u => u.LockedUntilUtc,
                    u => u.FailedLogins >= 4 ? (DateTimeOffset?)lockUntil : u.LockedUntilUtc)
                .SetProperty(u => u.FailedLogins, u => u.FailedLogins >= 4 ? 0 : u.FailedLogins + 1), ct);
            return Results.Unauthorized();
        }

        var hash = verification == PasswordVerificationResult.SuccessRehashNeeded
            ? passwords.HashPassword(user, request.Password) : user.PasswordHash;
        // Password verification/rehash above does not hold a database lock.
        // The conditional update, expired-session cleanup and new session are
        // one short transaction. A failure before commit rolls back lockout,
        // password-hash and expired-session changes together.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var updated = await eligible.ExecuteUpdateAsync(update => update
            .SetProperty(u => u.FailedLogins, 0)
            .SetProperty(u => u.LockedUntilUtc, (DateTimeOffset?)null)
            .SetProperty(u => u.PasswordHash, hash), ct);
        if (updated != 1)
            return Results.Unauthorized();

        var sessionId = Guid.NewGuid();
        var expiresUtc = DateTimeOffset.UtcNow.AddHours(8);
        // Discard expired rows for this user; other active browsers remain independent.
        await db.UserSessions.Where(s => s.UserId == user.Id && s.ExpiresUtc <= now)
            .ExecuteDeleteAsync(ct);
        db.UserSessions.Add(new RacUserSession
        {
            Id = sessionId, UserId = user.Id, ExpiresUtc = expiresUtc
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        // Do not issue a protected cookie until the SQL session is committed.
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString("D")),
            new(ClaimTypes.Name, user.UserName),
            new(ClaimTypes.Role, user.Role),
            new(PasswordVersionClaim, Convert.ToBase64String(PasswordVersion(hash))),
            new(SessionIdClaim, sessionId.ToString("D"))
        };
        await context.SignInAsync(Scheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme)),
            new AuthenticationProperties
            {
                IsPersistent = false,
                AllowRefresh = false,
                ExpiresUtc = expiresUtc
            });
        return Results.Ok(new { userName = user.UserName, role = user.Role });
    }
}
