using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;

internal static partial class RacUniversityCurriculumWebProxy
{
    private const string PracticeDeclarationPath="/api/admin/university/practice-declarations";
    private const int MaxPracticeDeclarationBody=4096;
    private static readonly string[] DeclarationFlags=["originVerified","practiceVerified","certificationAuthorized","activationAuthorized","tradingAuthorized"];
    private sealed record PracticeObservation(string moduleId,string evidenceSha256,bool passed,string observedUtc);
    private sealed record PracticeDeclaration(string memberId,string planId,bool captureAcknowledged,PracticeObservation[] observations);

    private static async Task<IResult> ForwardPracticeDeclarationAsync(HttpContext context,IHttpClientFactory factory)
    {
        context.Response.Headers.CacheControl="no-store";
        if(context.Features.Get<IHttpRequestFeature>()?.RawTarget!=PracticeDeclarationPath||
            context.Request.Path.Value!=PracticeDeclarationPath)return Results.NotFound();
        if(!TrySession(context,out var session))return Results.StatusCode(StatusCodes.Status401Unauthorized);
        var csrf=context.Request.Headers[LeadershipCsrf];
        if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);
        if(context.Request.ContentLength is not (>=1 and <=MaxPracticeDeclarationBody)||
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
        var input=new byte[(int)context.Request.ContentLength!.Value];
        try
        {
            PracticeDeclaration? declaration;
            try
            {
                await context.Request.Body.ReadExactlyAsync(input,ct);
                using var doc=JsonDocument.Parse(input,new JsonDocumentOptions{MaxDepth=4,AllowDuplicateProperties=false});
                declaration=ParseDeclaration(doc.RootElement);
                if(declaration is null)return Results.BadRequest();
            }
            catch(JsonException){return Results.BadRequest();}
            catch(IOException) when(!ct.IsCancellationRequested){return Results.BadRequest();}
            finally{Array.Clear(input);}

            ct.ThrowIfCancellationRequested();
            // API remains authority for reviewer, plan, evidence scope and
            // session. Never forward arbitrary headers or raw request body.
            using var request=new HttpRequestMessage(HttpMethod.Post,PracticeDeclarationPath){
                Content=new StringContent(JsonSerializer.Serialize(declaration),Encoding.UTF8,"application/json")
            };
            request.Headers.TryAddWithoutValidation("Cookie",CookieName+"="+session);
            request.Headers.TryAddWithoutValidation(LeadershipCsrf,"1");
            using var response=await factory.CreateClient("RAC.Api").SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            ct.ThrowIfCancellationRequested();
            var status=(int)response.StatusCode;
            if(status!=200)return Results.StatusCode(status is 400 or 401 or 403 or 404?status:503);
            if(!string.Equals(response.Content.Headers.ContentType?.MediaType,"application/json",StringComparison.OrdinalIgnoreCase)||
                response.Content.Headers.ContentEncoding.Count>0||response.Content.Headers.ContentLength>MaxResponseBytes)return Unavailable();
            var bytes=new byte[MaxResponseBytes+1];
            try
            {
                await using var stream=await response.Content.ReadAsStreamAsync(ct);
                int count=0;
                while(count<bytes.Length)
                {
                    int n=await stream.ReadAsync(bytes.AsMemory(count),ct);if(n==0)break;count+=n;
                }
                ct.ThrowIfCancellationRequested();
                if(count>MaxResponseBytes)return Unavailable();
                using var doc=JsonDocument.Parse(bytes.AsMemory(0,count),new JsonDocumentOptions{MaxDepth=3,AllowDuplicateProperties=false});
                if(!ValidPracticeDeclarationReceipt(doc.RootElement,declaration.observations.All(x=>x.passed)))return Unavailable();
                ct.ThrowIfCancellationRequested();
                return Results.Json(doc.RootElement.Clone());
            }
            catch(JsonException){return Unavailable();}
            finally{Array.Clear(bytes);}
        }
        catch(HttpRequestException) when(!caller.IsCancellationRequested){return Unavailable();}
        catch(IOException) when(!caller.IsCancellationRequested){return Unavailable();}
        catch(OperationCanceledException) when(!caller.IsCancellationRequested){return Unavailable();}
    }

    private static PracticeDeclaration? ParseDeclaration(JsonElement data)
    {
        if(!Exact(data,["memberId","planId","captureAcknowledged","observations"])||
            !CanonicalDeclarationString(data,"memberId",out var member)||!DeclarationMember(member)||
            !CanonicalDeclarationString(data,"planId",out var plan)||!DeclarationDigest(plan)||
            data.GetProperty("captureAcknowledged").ValueKind!=JsonValueKind.True)return null;
        var items=data.GetProperty("observations");
        if(items.ValueKind!=JsonValueKind.Array||items.GetArrayLength() is <1 or >7)return null;
        var modules=new HashSet<string>(StringComparer.Ordinal);
        var hashes=new HashSet<string>(StringComparer.Ordinal);
        var observations=new List<PracticeObservation>();
        foreach(var item in items.EnumerateArray())
        {
            if(!Exact(item,["moduleId","evidenceSha256","passed","observedUtc"])||
                !CanonicalDeclarationString(item,"moduleId",out var module)||!DeclarationModule(module)||!modules.Add(module)||
                !CanonicalDeclarationString(item,"evidenceSha256",out var hash)||!DeclarationDigest(hash)||!hashes.Add(hash)||
                !CanonicalDeclarationString(item,"observedUtc",out var time)||
                !DateTimeOffset.TryParseExact(time,"yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'",CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var observed)||observed==default||
                item.GetProperty("passed").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
            observations.Add(new(module,hash,item.GetProperty("passed").GetBoolean(),time));
        }
        return new(member,plan,true,observations.ToArray());
    }

    private static bool CanonicalDeclarationString(JsonElement data,string name,out string value)
    {
        var raw=data.GetProperty(name);
        value=raw.ValueKind==JsonValueKind.String?raw.GetString()??"":"";
        return value.Length>0&&raw.GetRawText()=="\""+value+"\"";
    }
    private static bool DeclarationMember(string id)=>id.Length is >=1 and <=80&&
        (id[0] is >= 'a' and <= 'z' or >= '0' and <= '9')&&id.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    private static bool DeclarationModule(string id)=>id.Length is >=1 and <=80&&
        id[0] is >= 'A' and <= 'Z'&&id.All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
    private static bool DeclarationDigest(string value)=>value.Length==64&&value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');

    private static bool ValidPracticeDeclarationReceipt(JsonElement data,bool allPassed)=>
        Exact(data,["assessmentSha256","created","assessmentStatus","verificationStatus",..DeclarationFlags])&&
        String(data,"assessmentSha256") is { } hash&&DeclarationDigest(hash)&&
        data.GetProperty("created").ValueKind is JsonValueKind.True or JsonValueKind.False&&
        (allPassed?String(data,"assessmentStatus") is "TRAINING_INCOMPLETE" or "INDEPENDENT_REVIEW_REQUIRED":
            String(data,"assessmentStatus")=="RETRAINING_REQUIRED")&&
        String(data,"verificationStatus")=="DECLARED_UNVERIFIED"&&DeclarationFlags.All(flag=>data.GetProperty(flag).ValueKind==JsonValueKind.False);
}
