using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;

// Purpose-specific proxy. The API owns authenticated owner identity,
// authorization and nomination persistence. No generic forwarding.
internal static class RacBrainLessonReferenceNominationWebProxy
{
    private const string Path="/api/admin/brain/lesson-reference-nomination";
    private const int MaximumBytes=8*1024;
    private static readonly TimeSpan Deadline=TimeSpan.FromSeconds(45);
    private static readonly Regex Target=new(
        @"\A/api/admin/brain/lesson-reference-nomination\?decisionId=([a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12})&packetDigest=([A-F0-9]{64})(?:&sourceMetadataSha256=([A-F0-9]{64}))?\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly Regex UtcStamp=new(
        @"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|\+00:00)\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly string[] Flags=["sourceContentVerified","lessonValidated","sharingAuthorized","executionAuthorized","tradingAuthorized"];
    private static readonly string[] Keys=["status","sourceMetadataSha256","nominatedUtc","nominationChanged",..Flags];
    internal static void Map(WebApplication app)=>app.MapMethods(Path,["GET","POST"],ForwardAsync);

    private static async Task<IResult> ForwardAsync(HttpContext context,IHttpClientFactory factory)
    {
        context.Response.Headers.CacheControl="no-store";
        var raw=context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        var capture=HttpMethods.IsPost(context.Request.Method);
        if(raw is null||raw.Length>275||context.Request.Path.Value!=Path||
            context.Request.ContentLength>0||context.Request.Headers.TransferEncoding.Count>0||
            context.Request.Headers.ContentEncoding.Count>0)
            return Results.NotFound();
        var match=Target.Match(raw);
        if(!match.Success||!Guid.TryParseExact(match.Groups[1].Value,"D",out var decision)||decision==Guid.Empty||
            capture!=match.Groups[3].Success)return Results.NotFound();
        if(!RacBrainDepartmentGraphReceiptWebProxy.TrySession(context.Request,out var session))
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        if(capture)
        {
            var csrf=context.Request.Headers["X-RAC-CSRF"];
            if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        var caller=context.RequestAborted;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(caller);
        budget.CancelAfter(Deadline);
        var ct=budget.Token;
        using var request=new HttpRequestMessage(capture?HttpMethod.Post:HttpMethod.Get,raw);
        request.Headers.TryAddWithoutValidation("Cookie","RAC.Session="+session);
        if(capture)request.Headers.TryAddWithoutValidation("X-RAC-CSRF","1");
        try
        {
            using var response=await factory.CreateClient("RAC.Api").SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            ct.ThrowIfCancellationRequested();
            var status=(int)response.StatusCode;
            if(status!=200)return Results.StatusCode(status is 400 or 401 or 403 or 404 or 409?status:503);
            if(!string.Equals(response.Content.Headers.ContentType?.MediaType,"application/json",StringComparison.OrdinalIgnoreCase)||
                response.Content.Headers.ContentEncoding.Count>0||response.Content.Headers.ContentLength>MaximumBytes)
                return Unavailable();
            var bytes=new byte[MaximumBytes+1];
            try
            {
                await using var stream=await response.Content.ReadAsStreamAsync(ct);
                var count=0;
                while(count<bytes.Length)
                {
                    var read=await stream.ReadAsync(bytes.AsMemory(count),ct);
                    if(read==0)break;
                    count+=read;
                }
                ct.ThrowIfCancellationRequested();
                if(count>MaximumBytes)return Unavailable();
                using var doc=JsonDocument.Parse(bytes.AsMemory(0,count),new JsonDocumentOptions{MaxDepth=6});
                if(!Valid(doc.RootElement,capture,match.Groups[3].Value,DateTimeOffset.UtcNow))return Unavailable();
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

    private static bool Valid(JsonElement root,bool capture,string previewHash,DateTimeOffset now)
    {
        if(root.ValueKind!=JsonValueKind.Object)return false;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var property in root.EnumerateObject())
            if(!seen.Add(property.Name)||!Keys.Contains(property.Name,StringComparer.Ordinal))return false;
        if(seen.Count!=Keys.Length||Flags.Any(flag=>root.GetProperty(flag).ValueKind!=JsonValueKind.False))return false;
        var hash=String(root,"sourceMetadataSha256");
        if(hash is not {Length:64}||!hash.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F')||
            (capture&&hash!=previewHash))return false;
        var changed=root.GetProperty("nominationChanged").ValueKind;
        if(changed is not (JsonValueKind.True or JsonValueKind.False)||(!capture&&changed!=JsonValueKind.False))return false;
        var status=String(root,"status");
        if(status=="REFERENCE_REVIEW_CANDIDATE")
            return !capture&&changed==JsonValueKind.False&&root.GetProperty("nominatedUtc").ValueKind==JsonValueKind.Null;
        if(status!="OWNER_NOMINATED_REFERENCE_ONLY"||String(root,"nominatedUtc") is not {Length:>=20 and <=33} utc||
            !UtcStamp.IsMatch(utc)||!root.GetProperty("nominatedUtc").TryGetDateTimeOffset(out var timestamp)||
            timestamp==default||timestamp.Offset!=TimeSpan.Zero||timestamp>now)return false;
        return changed==JsonValueKind.False||now-timestamp<TimeSpan.FromMinutes(1);
    }
    private static string? String(JsonElement root,string key)=>root.GetProperty(key).ValueKind==JsonValueKind.String?root.GetProperty(key).GetString():null;
    private static IResult Unavailable()=>Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
}
