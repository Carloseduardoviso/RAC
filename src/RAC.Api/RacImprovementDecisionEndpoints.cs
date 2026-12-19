using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Api.Security;

namespace RAC.Api;

public static class RacImprovementDecisionEndpoints
{
    public const string Policy = "RacImprovementHumanReviewer";
    private const int MaxBodyBytes = 16_384;
    private const int MaxIntegrityBodyBytes = 1_500_000;
    private static readonly Regex ProposalId = new(@"\AMEL-[0-9]{6}\z", RegexOptions.Compiled);
    private static readonly Regex Digest = new(@"\A[0-9A-F]{64}\z", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions RequestOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8
    };
    public sealed record DecisionRequest(string? ProposalDigest, string? Decision, string? Justification);
    public sealed record TransitionRequest(string? ProposalDigest, string? ToStatus, string? Justification);
    public sealed record AttestationRequest(Guid TransitionRequestId, string? Kind,
        string? EvidenceReference, string? EvidenceSha256, string? Justification);
    public sealed record IntegrityRequest(Guid AttestationId, byte[]? FileBytes);

    public static void MapRacImprovementDecisions(this WebApplication app, string repositoryRoot)
    {
        var group = app.MapGroup("/api/improvements/{proposalId}").RequireAuthorization(Policy);
        group.MapGet("/review", (string proposalId, HttpContext http, RacImprovementDecisionStore store) =>
            ExecuteAsync(http, proposalId, async () =>
                Results.Ok(await store.ReadReviewAsync(repositoryRoot, proposalId, http.User, http.RequestAborted))));
        group.MapGet("/transition-readiness", (string proposalId, HttpContext http, RacImprovementDecisionStore store) =>
            ExecuteAsync(http, proposalId, async () =>
                Results.Ok(await store.ReadTransitionReadinessAsync(repositoryRoot, proposalId,
                    http.User, http.RequestAborted))));
        group.MapGet("/decisions", (string proposalId, HttpContext http, RacImprovementDecisionStore store) =>
            ExecuteAsync(http, proposalId, async () =>
                Results.Ok(await store.ReadHistoryAsync(proposalId, http.User, http.RequestAborted))));
        group.MapGet("/transition-requests", (string proposalId, HttpContext http, RacImprovementDecisionStore store) =>
            ExecuteAsync(http, proposalId, async () =>
                Results.Ok(await store.ReadTransitionRequestsAsync(proposalId, http.User, http.RequestAborted))));
        group.MapGet("/evidence-preflight", (string proposalId, Guid? transitionRequestId,
            HttpContext http, RacImprovementDecisionStore store) =>
            ExecuteAsync(http, proposalId, async () =>
            {
                if (transitionRequestId is null || transitionRequestId == Guid.Empty)
                    return Results.BadRequest();
                return Results.Ok(await store.ReadEvidencePreflightAsync(repositoryRoot,
                    proposalId, transitionRequestId.Value, http.User, http.RequestAborted));
            }, allowPreflightQuery: true));
        group.MapGet("/evidence-integrity", (string proposalId, HttpContext http, RacImprovementDecisionStore store) =>
            ExecuteAsync(http, proposalId, async () =>
                Results.Ok(await store.ReadEvidenceIntegrityAsync(proposalId, http.User, http.RequestAborted))));
        group.MapPost("/evidence-integrity", (string proposalId, HttpContext http, RacImprovementDecisionStore store) =>
            ExecuteAsync(http, proposalId, async () =>
            {
                var result = await ReadStrictJsonAsync<IntegrityRequest>(http, MaxIntegrityBodyBytes);
                if (result.Error is not null) return result.Error;
                var request = result.Value;
                if (request is null || request.AttestationId == Guid.Empty ||
                    request.FileBytes is null || request.FileBytes.Length is < 1 or > 1_048_576)
                    return Results.BadRequest();
                var record = await store.CheckEvidenceIntegrityAsync(repositoryRoot, proposalId,
                    request.AttestationId, request.FileBytes, http.User, http.RequestAborted);
                return Results.Ok(new { state = "HASH_MATCH_ONLY", receipt = record,
                    ownerAuthorizationVerified = false, independentEvidenceVerified = false,
                    statusTransitionAuthorized = false, financialAuthorization = false });
            }));
        group.MapGet("/transition-attestations", (string proposalId, HttpContext http, RacImprovementDecisionStore store) =>
            ExecuteAsync(http, proposalId, async () =>
                Results.Ok(await store.ReadAttestationsAsync(proposalId, http.User, http.RequestAborted))));
        group.MapPost("/transition-attestations", (string proposalId, HttpContext http, RacImprovementDecisionStore store) =>
            ExecuteAsync(http, proposalId, async () =>
            {
                var result = await ReadStrictJsonAsync<AttestationRequest>(http);
                if (result.Error is not null) return result.Error;
                var request = result.Value;
                if (request is null || request.TransitionRequestId == Guid.Empty ||
                    request.Kind is not ("OWNER_EVIDENCE" or "INDEPENDENT_EVIDENCE") ||
                    request.EvidenceSha256 is null || !Digest.IsMatch(request.EvidenceSha256) ||
                    request.EvidenceReference is null ||
                    request.Justification is null)
                    return Results.BadRequest();
                var record = await store.RecordAttestationAsync(repositoryRoot, proposalId,
                    request.TransitionRequestId, request.Kind, request.EvidenceReference,
                    request.EvidenceSha256, request.Justification, http.User, http.RequestAborted);
                return Results.Ok(new { state = "EVIDENCIA_DECLARADA_NAO_VERIFICADA",
                    attestation = record, ownerAuthorizationVerified = false,
                    independentEvidenceVerified = false,
                    statusTransitionAuthorized = false, financialAuthorization = false });
            }));
        group.MapPost("/transition-requests", (string proposalId, HttpContext http, RacImprovementDecisionStore store) =>
            ExecuteAsync(http, proposalId, async () =>
            {
                var result = await ReadStrictJsonAsync<TransitionRequest>(http);
                if (result.Error is not null) return result.Error;
                var request = result.Value;
                if (request?.ProposalDigest is null || !Digest.IsMatch(request.ProposalDigest) ||
                    request.ToStatus is null || request.Justification is null ||
                    request.Justification.Trim().Length is < 20 or > 2000)
                    return Results.BadRequest();
                var record = await store.RequestTransitionAsync(repositoryRoot, proposalId,
                    request.ProposalDigest, request.ToStatus, request.Justification, http.User, http.RequestAborted);
                return Results.Ok(new { state = "SOLICITACAO_REGISTRADA_PENDENTE",
                    request = record, statusTransitionAuthorized = false, financialAuthorization = false });
            }));
        group.MapPost("/decisions", (string proposalId, HttpContext http, RacImprovementDecisionStore store) =>
            ExecuteAsync(http, proposalId, async () =>
            {
                if (!string.Equals(http.Request.Headers[RacAuthentication.CsrfHeader], "1", StringComparison.Ordinal))
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                if (!http.Request.HasJsonContentType())
                    return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                if (http.Request.ContentLength > MaxBodyBytes)
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

                // Bound both declared and chunked payloads before JSON deserialization.
                var bytes = new byte[MaxBodyBytes + 1];
                var count = 0;
                while (count < bytes.Length)
                {
                    var read = await http.Request.Body.ReadAsync(bytes.AsMemory(count), http.RequestAborted);
                    if (read == 0) break;
                    count += read;
                }
                if (count > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                DecisionRequest? request;
                try { request = JsonSerializer.Deserialize<DecisionRequest>(bytes.AsSpan(0, count), RequestOptions); }
                catch (JsonException) { return Results.BadRequest(); }
                if (request?.ProposalDigest is null || !Digest.IsMatch(request.ProposalDigest) ||
                    request.Decision is not ("APROVAR" or "REJEITAR") ||
                    request.Justification is null || request.Justification.Trim().Length is < 20 or > 2000)
                    return Results.BadRequest();
                var opinion = await store.RecordAsync(repositoryRoot, proposalId, request.ProposalDigest,
                    request.Decision, request.Justification, http.User, http.RequestAborted);
                return Results.Ok(new { state = "PARECER_REGISTRADO", opinion,
                    statusTransitionAuthorized = false, financialAuthorization = false });
            }));
    }

    private static async Task<(T? Value, IResult? Error)> ReadStrictJsonAsync<T>(HttpContext http, int limit = MaxBodyBytes)
    {
        if (!string.Equals(http.Request.Headers[RacAuthentication.CsrfHeader], "1", StringComparison.Ordinal))
            return (default, Results.StatusCode(StatusCodes.Status403Forbidden));
        if (!http.Request.HasJsonContentType())
            return (default, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));
        if (http.Request.ContentLength > limit)
            return (default, Results.StatusCode(StatusCodes.Status413PayloadTooLarge));
        var bytes = new byte[limit + 1];
        var count = 0;
        while (count < bytes.Length)
        {
            var read = await http.Request.Body.ReadAsync(bytes.AsMemory(count), http.RequestAborted);
            if (read == 0) break;
            count += read;
        }
        if (count > limit)
            return (default, Results.StatusCode(StatusCodes.Status413PayloadTooLarge));
        try { return (JsonSerializer.Deserialize<T>(bytes.AsSpan(0, count), RequestOptions), null); }
        catch (JsonException) { return (default, Results.BadRequest()); }
    }

    private static async Task<IResult> ExecuteAsync(HttpContext http, string proposalId,
        Func<Task<IResult>> action, bool allowPreflightQuery = false)
    {
        http.Response.Headers.CacheControl = "no-store";
        var identities = http.User.Identities.Where(x => x.IsAuthenticated).ToArray();
        if (identities.Length != 1 || identities[0].AuthenticationType != RacAuthentication.Scheme ||
            !Guid.TryParse(identities[0].FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) || id == Guid.Empty)
            return Results.Unauthorized();
        if (!ProposalId.IsMatch(proposalId) ||
            (allowPreflightQuery
                ? http.Request.Query.Count != 1 ||
                  !http.Request.Query.ContainsKey("transitionRequestId") ||
                  http.Request.Query["transitionRequestId"].Count != 1
                : http.Request.Query.Count != 0))
            return Results.BadRequest();
        try { return await action(); }
        catch (UnauthorizedAccessException) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        catch (RacImprovementDecisionStore.EvidenceDigestMismatchException)
        { return Results.UnprocessableEntity(new { error = "Hash do arquivo diferente do declarado." }); }
        catch (KeyNotFoundException) { return Results.NotFound(); }
        catch (ArgumentException) { return Results.BadRequest(); }
        catch (RacImprovementDecisionStore.DocumentsUnavailableException)
        { return Results.Problem("Documentacao indisponivel.", statusCode: 503); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        { return Results.Conflict(new { error = "Parecer ja registrado." }); }
        catch (DbUpdateException) { return Results.Problem("Persistencia indisponivel.", statusCode: 503); }
        catch (SqlException) { return Results.Problem("Persistencia indisponivel.", statusCode: 503); }
        catch (InvalidOperationException) { return Results.Conflict(new { error = "Parecer nao aceito; revise a proposta." }); }
    }
}
