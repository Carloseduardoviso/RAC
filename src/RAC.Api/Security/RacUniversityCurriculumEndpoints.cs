using System.Data;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api.Security;

// Consultative RAC University curriculum and declarations, not verified training or permission.
internal static partial class RacUniversityCurriculumEndpoints
{
    private const string Path="/api/admin/university/curriculum";
    private const string RegistryMigration="20261202004816_OrganizationRegistry";
    private const string SessionClaim="rac:session-id";
    private const int MaxRawTargetLength=140;
    internal sealed class BoundaryMetadata { }
    private static readonly Regex CanonicalTarget=new(
        @"\A/api/admin/university/curriculum\?memberId=([a-z0-9][a-z0-9_-]{0,79})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    internal static void MapRacUniversityCurriculum(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Path,ReadAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
        endpoints.MapPost(PracticeDeclarationPath,CapturePracticeDeclarationAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacRiskReviewer");
        endpoints.MapPost(LeadershipReceiptPath,CaptureLeadershipDemandAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
        endpoints.MapPost(LeadershipProposalReceiptPath,CaptureLeadershipProposalAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
        endpoints.MapGet(FormationPath,ReadFormationDemandAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
        endpoints.MapGet(SyntheticLabCatalogPath,ReadSyntheticLabAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
        endpoints.MapGet(SyntheticLabPath,ReadSyntheticLabAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
        endpoints.MapGet(LeadershipTaskEvidencePath,ReadLeadershipTaskEvidenceAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
        endpoints.MapGet(CompetencyGapPath,ReadCompetencyGapAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
        endpoints.MapGet(LessonReferencePath,ReadLessonReferenceAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
        endpoints.MapGet(PracticePath,ReadPracticeAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
        endpoints.MapGet(RetrainingPath,ReadRetrainingAsync).WithMetadata(new BoundaryMetadata())
            .RequireAuthorization("RacWalletOwner");
    }

    // Scope failure normalization and cache policy to University read endpoints,
    // including failures inside existing cookie validation.
    internal static void UseRacUniversityBoundary(this IApplicationBuilder app)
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
                context.Response.Clear();
                context.Response.StatusCode=StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers.CacheControl="no-store";
            }
        });
    }

    private static async Task<IResult> ReadAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>MaxRawTargetLength||http.Request.ContentLength>0||
            http.Request.Headers.TransferEncoding.Count>0)
            return Results.BadRequest();
        var match=CanonicalTarget.Match(raw);
        if(!match.Success)return Results.BadRequest();
        try
        {
            var curriculum=await ReadCurriculumAsync(factory,http.User,match.Groups[1].Value,ct);
            // Explicit allowlist only. No user or agent secret, names, hierarchy,
            // declarations, observations, private memory or authorization grant.
            return Results.Ok(new
            {
                memberId=curriculum.Plan.MemberId,
                memberState=curriculum.MemberState,
                role=curriculum.Plan.Role,
                planId=curriculum.Plan.PlanId,
                status=curriculum.Plan.Status,
                requiredModules=curriculum.Plan.RequiredModules,
                trainingVerified=false,certificationAuthorized=false,
                activationAuthorized=false,tradingAuthorized=false
            });
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when ((ex is SqlException or TimeoutException or InvalidOperationException) &&
            !ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }

    private sealed record Curriculum(string MemberState,RacOrganizationTrainingPolicy.Plan Plan);

    private static async Task<Curriculum> ReadCurriculumAsync(IDbContextFactory<RacDbContext> factory,
        ClaimsPrincipal principal,string memberId,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (ownerId,sessionId)=RequireOwnerPrincipal(principal);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
        var applied=await db.Database.GetAppliedMigrationsAsync(ct);
        if(!applied.Contains(RegistryMigration,StringComparer.Ordinal))
            throw new InvalidOperationException("Organization registry unavailable.");

        var curriculum=await ReadCurrentCurriculumAsync(db,memberId,ct);
        // The owner/session rows and selected member are read in the same
        // serializable snapshot. Recheck clock expiry before returning.
        await RequireActiveOwnerAsync(db,ownerId,sessionId,DateTimeOffset.UtcNow,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return curriculum;
    }

    private static async Task<Curriculum> ReadCurrentCurriculumAsync(RacDbContext db,string memberId,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)throw new InvalidOperationException("Active transaction required.");
        // Exactly one scoped identity and only fields needed to construct the
        // curriculum. No full registry enumeration or materialization of PII.
        var member=await db.OrganizationMembers.AsNoTracking().Where(x=>x.Id==memberId)
            .Select(x=>new{x.Id,x.Role,x.State}).SingleOrDefaultAsync(ct);
        if(member is null||member.Id!=memberId)
            throw new UnauthorizedAccessException("Curriculum scope unavailable.");
        if(member.State is not ("REGISTERED" or "PENDING_HOMOLOGATION" or "ACTIVE" or "DRAINING"))
            throw new InvalidOperationException("Organization member state unavailable.");
        RacOrganizationTrainingPolicy.Plan plan;
        try{plan=RacOrganizationTrainingPolicy.Create(member.Id,member.Role);}
        catch(ArgumentException ex){throw new InvalidOperationException("Organization curriculum unavailable.",ex);}
        return new(member.State,plan);
    }

    internal static (Guid OwnerId,Guid SessionId) RequireOwnerPrincipal(ClaimsPrincipal principal)
    {
        var identities=principal.Identities.ToArray();
        if(identities.Length!=1||!identities[0].IsAuthenticated||
            identities[0].AuthenticationType!=RacAuthentication.Scheme)
            throw new UnauthorizedAccessException("Authenticated owner required.");
        var identity=identities[0];
        var owners=identity.FindAll(ClaimTypes.NameIdentifier).Select(x=>x.Value).ToArray();
        var sessions=identity.FindAll(SessionClaim).Select(x=>x.Value).ToArray();
        var roles=identity.FindAll(ClaimTypes.Role).Select(x=>x.Value).ToArray();
        if(owners.Length!=1||sessions.Length!=1||roles.Length!=1||roles[0]!=RacRoles.Administrator||
           !Guid.TryParse(owners[0],out var ownerId)||ownerId==Guid.Empty||
           !Guid.TryParse(sessions[0],out var sessionId)||sessionId==Guid.Empty)
            throw new UnauthorizedAccessException("Authenticated owner required.");
        return(ownerId,sessionId);
    }

    internal static async Task RequireActiveOwnerAsync(RacDbContext db,Guid ownerId,Guid sessionId,
        DateTimeOffset now,CancellationToken ct)
    {
        var owner=await db.Users.AsNoTracking().Where(x=>x.Id==ownerId)
            .Select(x=>new{x.Enabled,x.Role}).SingleOrDefaultAsync(ct);
        if(owner is null||!owner.Enabled||owner.Role!=RacRoles.Administrator||
            !await db.UserSessions.AsNoTracking().AnyAsync(x=>x.Id==sessionId&&x.UserId==ownerId&&x.ExpiresUtc>now,ct))
            throw new UnauthorizedAccessException("Active owner required.");
    }
}
