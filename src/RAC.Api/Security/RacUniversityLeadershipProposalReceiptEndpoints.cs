using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;

namespace RAC.Api.Security;

internal static partial class RacUniversityCurriculumEndpoints
{
    private const string LeadershipProposalReceiptPath="/api/admin/university/leadership-proposal-receipts";
    private const int MaxLeadershipProposalReceiptBody=2048;

    private static async Task<IResult> CaptureLeadershipProposalAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        if(http.Features.Get<IHttpRequestFeature>()?.RawTarget!=LeadershipProposalReceiptPath||
            http.Request.Path.Value!=LeadershipProposalReceiptPath||
            http.Request.ContentLength is not (>=1 and <=MaxLeadershipProposalReceiptBody)||
            http.Request.Headers.TransferEncoding.Count>0||http.Request.Headers.ContentEncoding.Count>0||
            !MediaTypeHeaderValue.TryParse(http.Request.ContentType,out var contentType)||
            !string.Equals(contentType.MediaType,"application/json",StringComparison.OrdinalIgnoreCase)||
            contentType.Parameters.Any(p=>!string.Equals(p.Name,"charset",StringComparison.OrdinalIgnoreCase)||
                !string.Equals(p.Value,"utf-8",StringComparison.OrdinalIgnoreCase))||contentType.Parameters.Count>1)
            return Results.BadRequest();
        var csrf=http.Request.Headers[RacAuthentication.CsrfHeader];
        if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);

        var bytes=new byte[(int)http.Request.ContentLength!.Value];
        RacOrganizationLeadershipProposalReader.Request request;
        try
        {
            await http.Request.Body.ReadExactlyAsync(bytes,ct);
            using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=2});
            if(doc.RootElement.ValueKind!=JsonValueKind.Object)return Results.BadRequest();
            var fields=new Dictionary<string,JsonElement>(StringComparer.Ordinal);
            foreach(var property in doc.RootElement.EnumerateObject())
                if(!fields.TryAdd(property.Name,property.Value))return Results.BadRequest();
            string[] keys=["id","name","role","departmentId","reportsTo","maxDirectReports","maxOutstandingTasks","demandEvidenceSha256","captureAcknowledged"];
            if(fields.Count!=keys.Length||keys.Any(k=>!fields.ContainsKey(k))||
                fields["captureAcknowledged"].ValueKind!=JsonValueKind.True||
                !CanonicalThreshold(fields["maxDirectReports"],out var direct)||
                !CanonicalThreshold(fields["maxOutstandingTasks"],out var outstanding))
                return Results.BadRequest();
            string? Text(string key)=>fields[key].ValueKind==JsonValueKind.String?fields[key].GetString():null;
            var id=Text("id");var name=Text("name");var role=Text("role");var department=Text("departmentId");
            var supervisor=Text("reportsTo");var digest=Text("demandEvidenceSha256");
            if(id is not {Length:>8 and <=80}||!id.StartsWith("virtual-",StringComparison.Ordinal)||!LowerId(id)||
                string.IsNullOrWhiteSpace(name)||name.Length>100||name!=name.Trim()||name.Any(char.IsControl)||
                role is not {Length:>5 and <=80}||!role.StartsWith("LEAD_",StringComparison.Ordinal)||
                role.Any(c=>!(char.IsAsciiLetterUpper(c)||char.IsAsciiDigit(c)||c=='_'))||
                department is not {Length:>0 and <=80}||!LowerId(department)||
                supervisor is not {Length:>0 and <=80}||supervisor.Any(c=>!(char.IsAsciiLetterLower(c)||char.IsAsciiDigit(c)||c is '-' or '_'))||
                digest is not {Length:64}||digest.Any(c=>!(char.IsAsciiDigit(c)||c is >= 'A' and <= 'F')))
                return Results.BadRequest();
            request=new(id,name,role,department,supervisor,direct,outstanding,digest);
        }
        catch(JsonException){return Results.BadRequest();}
        catch(IOException) when(!ct.IsCancellationRequested){return Results.BadRequest();}
        finally{Array.Clear(bytes);}

        try
        {
            var receipt=await new RacOrganizationLeadershipProposalArchive(factory).RecordForOwnerAsync(http.User,request,ct);
            // Proposal capture is a document only. No actor, name, source JSON,
            // supervisor/load, approval, credential or permissions in response.
            return Results.Ok(new{
                proposedMemberId=receipt.Proposal.Id,proposalSha256=receipt.Proposal.ProposalSha256,
                demandEvidenceSha256=receipt.Proposal.DemandEvidenceSha256,state=receipt.Proposal.State,
                created=receipt.Created,independentEvidenceVerified=false,registrationAuthorized=false,
                executionAuthorized=false,activationAuthorized=false,tradingAuthorized=false
            });
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException or ArgumentException)&&!ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }

    private static bool LowerId(string value)=>value.All(c=>char.IsAsciiLetterLower(c)||char.IsAsciiDigit(c)||c=='-');
}