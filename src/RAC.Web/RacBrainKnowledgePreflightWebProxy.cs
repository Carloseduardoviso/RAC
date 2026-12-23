using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;

/// <summary>Owner-only diagnostic; never a retrieval, license or trading grant.
/// The API remains the authority for the owner session and persisted metadata.</summary>
internal static class RacBrainKnowledgePreflightWebProxy
{
    private const string Path="/api/admin/brain/knowledge-preflight";
    private const int MaximumBytes=2048;
    private static readonly TimeSpan Deadline=TimeSpan.FromSeconds(15);
    private static readonly Regex CanonicalTarget=new(
        @"\A/api/admin/brain/knowledge-preflight\?memoryId=([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly string[] Flags=["scopeVerified","licenseVerified","reviewerIdentityVerified",
        "canPersistEmbedding","canRetrieve","tradingAuthorized"];
    private static readonly string[] Mandatory=["SCOPE_ACL_REQUIRED","ABSTRACT_RIGHTS_REQUIRED",
        "AUTHENTICATED_REVIEW_REQUIRED","EMBEDDING_RECEIPT_REQUIRED"];

    internal static void Map(WebApplication app)=>app.MapGet(Path,ForwardAsync);

    private static async Task<IResult> ForwardAsync(HttpContext context,IHttpClientFactory factory)
    {
        context.Response.Headers.CacheControl="no-store";
        var raw=context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>100||context.Request.Path.Value!=Path||
            context.Request.ContentLength>0||context.Request.Headers.TransferEncoding.Count>0||
            context.Request.Headers.ContentEncoding.Count>0)
            return Results.NotFound();
        var match=CanonicalTarget.Match(raw);
        if(!match.Success||!Guid.TryParseExact(match.Groups[1].Value,"D",out var id)||id==Guid.Empty)
            return Results.NotFound();
        if(!TrySession(context.Request,out var session))
            return Results.StatusCode(StatusCodes.Status401Unauthorized);

        var caller=context.RequestAborted;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(caller);
        budget.CancelAfter(Deadline);
        var ct=budget.Token;
        using var request=new HttpRequestMessage(HttpMethod.Get,raw);
        request.Headers.TryAddWithoutValidation("Cookie","RAC.Session="+session);
        try
        {
            using var response=await factory.CreateClient("RAC.Api").SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            ct.ThrowIfCancellationRequested();
            var status=(int)response.StatusCode;
            if(status!=200)return Results.StatusCode(status is 400 or 401 or 403 or 404?status:503);
            if(!string.Equals(response.Content.Headers.ContentType?.MediaType,"application/json",StringComparison.OrdinalIgnoreCase)||
                response.Content.Headers.ContentEncoding.Count>0||response.Content.Headers.ContentLength>MaximumBytes)
                return Unavailable();
            var bytes=new byte[MaximumBytes+1];
            try
            {
                await using var stream=await response.Content.ReadAsStreamAsync(ct);
                int count=0;
                while(count<bytes.Length)
                {
                    var read=await stream.ReadAsync(bytes.AsMemory(count),ct);
                    if(read==0)break;
                    count+=read;
                }
                ct.ThrowIfCancellationRequested();
                if(count>MaximumBytes)return Unavailable();
                using var doc=JsonDocument.Parse(bytes.AsMemory(0,count),new JsonDocumentOptions{MaxDepth=4});
                if(!Valid(doc.RootElement))return Unavailable();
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

    private static IResult Unavailable()=>Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    private static bool TrySession(HttpRequest request,out string session)
    {
        // Do not let a percent-encoded cookie name alias the literal owner cookie.
        // The shared parser rejects duplicate, malformed and case-ambiguous names.
        session="";
        foreach(var header in request.Headers.Cookie)
        {
            if(header is null)continue;
            foreach(var pair in header.Split(';'))
            {
                var name=pair.Split('=',2)[0].Trim();
                if(name.Contains('%')&&string.Equals(Uri.UnescapeDataString(name),"RAC.Session",StringComparison.OrdinalIgnoreCase))
                    return false;
            }
        }
        return RacBrainDepartmentGraphReceiptWebProxy.TrySession(request,out session);
    }

    private static bool Valid(JsonElement root)
    {
        if(!Exact(root,["status","sourceKind","recordedReviewState","licenseMetadataState","blockers",..Flags])||
            String(root,"status")!="RETRIEVAL_BLOCKED"||
            Flags.Any(flag=>root.GetProperty(flag).ValueKind!=JsonValueKind.False))return false;
        var kind=String(root,"sourceKind");var review=String(root,"recordedReviewState");var license=String(root,"licenseMetadataState");
        var expected=new List<string>(Mandatory);
        if(kind=="UNAVAILABLE")
        {
            if(review!="UNAVAILABLE"||license!="UNAVAILABLE")return false;
            expected.Add("SOURCE_METADATA_UNAVAILABLE");
        }
        else
        {
            if(review is not ("REVIEW_COMPLETE" or "PENDING_REVIEW" or "REJECTED" or "INVALID_REVIEW"))return false;
            if(kind=="KNOWLEDGE")
            {
                if(license is not ("DECLARED_CC0_METADATA" or "LICENSE_METADATA_MISSING" or "LICENSE_METADATA_REJECTED"))return false;
            }
            else if(kind!="QUANTITATIVE_EXECUTION"||license!="NOT_ABSTRACT_LICENSE_EVIDENCE")return false;
            if(review!="REVIEW_COMPLETE")expected.Add("RECORDED_COUNCIL_NOT_COMPLETE");
            if(license!="DECLARED_CC0_METADATA")expected.Add("LICENSE_METADATA_NOT_CANDIDATE");
        }
        var blockers=root.GetProperty("blockers");
        if(blockers.ValueKind!=JsonValueKind.Array||blockers.GetArrayLength()!=expected.Count)return false;
        int i=0;
        foreach(var blocker in blockers.EnumerateArray())
            if(blocker.ValueKind!=JsonValueKind.String||blocker.GetString()!=expected[i++])return false;
        return true;
    }

    private static bool Exact(JsonElement value,IReadOnlyList<string> keys)
    {
        if(value.ValueKind!=JsonValueKind.Object)return false;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var p in value.EnumerateObject())
            if(!seen.Add(p.Name)||!keys.Contains(p.Name,StringComparer.Ordinal))return false;
        return seen.Count==keys.Count;
    }
    private static string? String(JsonElement value,string key)=>
        value.GetProperty(key).ValueKind==JsonValueKind.String?value.GetProperty(key).GetString():null;
}
