using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Api.Security;

internal static partial class RacUniversityCurriculumEndpoints
{
    private const string PracticeDeclarationPath="/api/admin/university/practice-declarations";
    private const int MaxPracticeDeclarationBody=4096;

    private static async Task<IResult> CapturePracticeDeclarationAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        if(http.Features.Get<IHttpRequestFeature>()?.RawTarget!=PracticeDeclarationPath||
            http.Request.Path.Value!=PracticeDeclarationPath||
            http.Request.ContentLength is not (>=1 and <=MaxPracticeDeclarationBody)||
            http.Request.Headers.TransferEncoding.Count>0||http.Request.Headers.ContentEncoding.Count>0||
            !MediaTypeHeaderValue.TryParse(http.Request.ContentType,out var type)||
            !string.Equals(type.MediaType,"application/json",StringComparison.OrdinalIgnoreCase)||
            type.Parameters.Any(p=>!string.Equals(p.Name,"charset",StringComparison.OrdinalIgnoreCase)||
                !string.Equals(p.Value,"utf-8",StringComparison.OrdinalIgnoreCase))||type.Parameters.Count>1)
            return Results.BadRequest();
        var csrf=http.Request.Headers[RacAuthentication.CsrfHeader];
        if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);
        var bytes=new byte[(int)http.Request.ContentLength!.Value];
        string memberId,planId;
        RacOrganizationTrainingPolicy.Observation[] observations;
        try
        {
            await http.Request.Body.ReadExactlyAsync(bytes,ct);
            using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=4,AllowDuplicateProperties=false});
            var root=doc.RootElement;
            if(!ExactDeclaration(root,["memberId","planId","captureAcknowledged","observations"])||
                !DeclarationString(root,"memberId",out memberId)||!CanonicalMemberDeclaration(memberId)||
                !DeclarationString(root,"planId",out planId)||!DeclarationDigest(planId)||
                root.GetProperty("captureAcknowledged").ValueKind!=JsonValueKind.True)
                return Results.BadRequest();
            var items=root.GetProperty("observations");
            if(items.ValueKind!=JsonValueKind.Array||items.GetArrayLength() is <1 or >7)return Results.BadRequest();
            var rows=new List<RacOrganizationTrainingPolicy.Observation>();
            var modules=new HashSet<string>(StringComparer.Ordinal);
            var hashes=new HashSet<string>(StringComparer.Ordinal);
            foreach(var row in items.EnumerateArray())
            {
                if(!ExactDeclaration(row,["moduleId","evidenceSha256","passed","observedUtc"])||
                    !DeclarationString(row,"moduleId",out var module)||!CanonicalModuleDeclaration(module)||!modules.Add(module)||
                    !DeclarationString(row,"evidenceSha256",out var digest)||!DeclarationDigest(digest)||!hashes.Add(digest)||
                    !DeclarationString(row,"observedUtc",out var time)||
                    !DateTimeOffset.TryParseExact(time,"yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'",CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var observed)||observed==default||
                    row.GetProperty("passed").ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    return Results.BadRequest();
                rows.Add(new(module,digest,row.GetProperty("passed").GetBoolean(),observed,planId));
            }
            observations=rows.ToArray();
        }
        catch(JsonException){return Results.BadRequest();}
        catch(IOException) when(!ct.IsCancellationRequested){return Results.BadRequest();}
        finally{Array.Clear(bytes);}

        try
        {
            // Explicit submission of a human declaration, never upload or
            // retrieve the underlying evidence, link to private memory or
            // convert a synthetic exercise into a training observation.
            var receipt=await new RacOrganizationTrainingAssessmentStore(factory,TimeProvider.System)
                .RecordForSessionAsync(http.User,memberId,planId,observations,ct);
            return Results.Ok(new{
                assessmentSha256=receipt.AssessmentSha256,created=receipt.Created,assessmentStatus=receipt.AssessmentStatus,
                verificationStatus=receipt.VerificationStatus,originVerified=false,practiceVerified=false,
                certificationAuthorized=false,activationAuthorized=false,tradingAuthorized=false
            });
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(ArgumentException) when(!ct.IsCancellationRequested){return Results.BadRequest();}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException)&&!ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }

    private static bool ExactDeclaration(JsonElement data,string[] fields)=>
        data.ValueKind==JsonValueKind.Object&&data.EnumerateObject().Count()==fields.Length&&
        fields.All(field=>data.TryGetProperty(field,out _));

    private static bool DeclarationString(JsonElement data,string field,out string value)
    {
        var raw=data.GetProperty(field);
        value=raw.ValueKind==JsonValueKind.String?raw.GetString()??"":"";
        // All accepted values are ASCII canonical tokens. Reject alternate
        // escaped token spelling rather than normalize a different request.
        return value.Length>0&&raw.GetRawText()=="\""+value+"\"";
    }
    private static bool CanonicalMemberDeclaration(string id)=>id.Length is >=1 and <=80&&
        (id[0] is >= 'a' and <= 'z' or >= '0' and <= '9')&&id.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    private static bool CanonicalModuleDeclaration(string id)=>id.Length is >=1 and <=80&&
        id[0] is >= 'A' and <= 'Z'&&id.All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
    private static bool DeclarationDigest(string value)=>value.Length==64&&value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
}
