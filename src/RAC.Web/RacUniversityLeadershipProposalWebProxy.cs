using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;

// Explicit, manually acknowledged capture of a consultative leadership proposal.
// The API is the authority for owner authentication and the actual archive.
internal static partial class RacUniversityCurriculumWebProxy
{
    private const string LeadershipProposalPath="/api/admin/university/leadership-proposal-receipts";
    private const int MaxLeadershipProposalBody=2048;
    private static readonly string[] LeadershipProposalFlags=["independentEvidenceVerified","registrationAuthorized","executionAuthorized","activationAuthorized","tradingAuthorized"];

    private static async Task<IResult> ForwardLeadershipProposalCaptureAsync(HttpContext context,IHttpClientFactory factory)
    {
        context.Response.Headers.CacheControl="no-store";
        if(context.Features.Get<IHttpRequestFeature>()?.RawTarget!=LeadershipProposalPath||
            context.Request.Path.Value!=LeadershipProposalPath)return Results.NotFound();
        if(!TrySession(context,out var session))return Results.StatusCode(StatusCodes.Status401Unauthorized);
        var csrf=context.Request.Headers[LeadershipCsrf];
        if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);

        if(context.Request.ContentLength is not (>=1 and <=MaxLeadershipProposalBody)||
            context.Request.Headers.TransferEncoding.Count>0||context.Request.Headers.ContentEncoding.Count>0||
            !MediaTypeHeaderValue.TryParse(context.Request.ContentType,out var contentType)||
            !string.Equals(contentType.MediaType,"application/json",StringComparison.OrdinalIgnoreCase)||
            contentType.Parameters.Count>1||contentType.Parameters.Any(p=>
                !string.Equals(p.Name,"charset",StringComparison.OrdinalIgnoreCase)||
                !string.Equals(p.Value,"utf-8",StringComparison.OrdinalIgnoreCase)))return Results.BadRequest();

        var caller=context.RequestAborted;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(caller);
        budget.CancelAfter(Deadline);
        var ct=budget.Token;
        string id="",name="",role="",department="",supervisor="",digest="";int direct=0,outstanding=0;
        var input=new byte[(int)context.Request.ContentLength!.Value];
        try
        {
            try
            {
                await context.Request.Body.ReadExactlyAsync(input,ct);
                using var doc=JsonDocument.Parse(input,new JsonDocumentOptions{MaxDepth=2});
                var data=doc.RootElement;
                if(!Exact(data,["id","name","role","departmentId","reportsTo","maxDirectReports","maxOutstandingTasks","demandEvidenceSha256","captureAcknowledged"])||
                    !CanonicalLeadershipThreshold(data.GetProperty("maxDirectReports"),out direct)||
                    !CanonicalLeadershipThreshold(data.GetProperty("maxOutstandingTasks"),out outstanding)||
                    data.GetProperty("captureAcknowledged").ValueKind!=JsonValueKind.True)return Results.BadRequest();
                id=String(data,"id")??"";name=String(data,"name")??"";role=String(data,"role")??"";
                department=String(data,"departmentId")??"";supervisor=String(data,"reportsTo")??"";digest=String(data,"demandEvidenceSha256")??"";
                if(id.Length<=8||!id.StartsWith("virtual-",StringComparison.Ordinal)||!CanonicalProposalId(id,false)||
                    string.IsNullOrWhiteSpace(name)||name.Length>100||name.Trim()!=name||name.Any(char.IsControl)||
                    role.Length is <=5 or >80||!role.StartsWith("LEAD_",StringComparison.Ordinal)||
                    role.Any(c=>!(char.IsAsciiLetterUpper(c)||char.IsAsciiDigit(c)||c=='_'))||
                    !CanonicalProposalId(department,false)||!CanonicalProposalId(supervisor,true)||!CanonicalProposalDigest(digest))return Results.BadRequest();
            }
            catch(JsonException){return Results.BadRequest();}
            catch(InvalidOperationException){return Results.BadRequest();}
            catch(IOException) when(!ct.IsCancellationRequested){return Results.BadRequest();}
            finally{Array.Clear(input);}

            ct.ThrowIfCancellationRequested();
            // Re-serialize an allowlist, never forward raw input or arbitrary
            // headers. No retries: after send a timeout may still mean capture.
            using var request=new HttpRequestMessage(HttpMethod.Post,LeadershipProposalPath)
            {
                Content=new StringContent(JsonSerializer.Serialize(new{id,name,role,departmentId=department,reportsTo=supervisor,maxDirectReports=direct,maxOutstandingTasks=outstanding,demandEvidenceSha256=digest,captureAcknowledged=true}),
                    Encoding.UTF8,"application/json")
            };
            request.Headers.TryAddWithoutValidation("Cookie",CookieName+"="+session);
            request.Headers.TryAddWithoutValidation(LeadershipCsrf,"1");

            using var response=await factory.CreateClient("RAC.Api").SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            ct.ThrowIfCancellationRequested();
            var status=(int)response.StatusCode;
            if(status!=200)return Results.StatusCode(status is 400 or 401 or 403 or 404 or 409?status:503);
            if(!string.Equals(response.Content.Headers.ContentType?.MediaType,"application/json",StringComparison.OrdinalIgnoreCase)||
                response.Content.Headers.ContentEncoding.Count>0||response.Content.Headers.ContentLength>MaxResponseBytes)
                return Unavailable();
            var bytes=new byte[MaxResponseBytes+1];
            try
            {
                await using var stream=await response.Content.ReadAsStreamAsync(ct);
                int count=0;
                while(count<bytes.Length)
                {
                    int read=await stream.ReadAsync(bytes.AsMemory(count),ct);
                    if(read==0)break;
                    count+=read;
                }
                ct.ThrowIfCancellationRequested();
                if(count>MaxResponseBytes)return Unavailable();
                using var doc=JsonDocument.Parse(bytes.AsMemory(0,count),new JsonDocumentOptions{MaxDepth=3});
                if(!ValidLeadershipProposalReceipt(doc.RootElement,id,digest))return Unavailable();
                ct.ThrowIfCancellationRequested();
                return Results.Json(doc.RootElement.Clone());
            }
            catch(JsonException){return Unavailable();}
            catch(InvalidOperationException){return Unavailable();}
            finally{Array.Clear(bytes);}
        }
        catch(HttpRequestException) when(!caller.IsCancellationRequested){return Unavailable();}
        catch(IOException) when(!caller.IsCancellationRequested){return Unavailable();}
        catch(OperationCanceledException) when(!caller.IsCancellationRequested){return Unavailable();}
    }

    private static bool CanonicalProposalId(string value,bool allowUnderscore)=>
        value.Length is >=1 and <=80&&value.All(c=>char.IsAsciiLetterLower(c)||char.IsAsciiDigit(c)||c=='-'||allowUnderscore&&c=='_');

    private static bool CanonicalProposalDigest(string value)=>
        value.Length==64&&value.All(c=>char.IsAsciiDigit(c)||c is >= 'A' and <= 'F');

    private static bool ValidLeadershipProposalReceipt(JsonElement data,string id,string digest)=>
        Exact(data,["proposedMemberId","proposalSha256","demandEvidenceSha256","state","created",..LeadershipProposalFlags])&&
        String(data,"proposedMemberId")==id&&String(data,"demandEvidenceSha256")==digest&&
        String(data,"proposalSha256") is { } hash&&CanonicalProposalDigest(hash)&&
        String(data,"state")=="PENDING_HOMOLOGATION"&&
        data.GetProperty("created").ValueKind is JsonValueKind.True or JsonValueKind.False&&
        LeadershipProposalFlags.All(flag=>data.GetProperty(flag).ValueKind==JsonValueKind.False);
}
