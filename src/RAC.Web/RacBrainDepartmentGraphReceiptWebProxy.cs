using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;

/// <summary>Read-only comparison of the minimal department registry receipt.
/// Capture is deliberately not mapped in Web. The configured API remains the
/// authority for the owner cookie, scope and current registry evidence.</summary>
internal static class RacBrainDepartmentGraphReceiptWebProxy
{
    private const string Path="/api/admin/brain/department-graph-receipt";
    private const int MaximumBytes=8*1024;
    private static readonly TimeSpan Deadline=TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Freshness=TimeSpan.FromMinutes(1);
    private static readonly Regex CanonicalTarget=new(
        @"\A/api/admin/brain/department-graph-receipt\?departmentId=([a-z0-9][a-z0-9-]{0,79})&limit=([1-9][0-9]{0,2})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly Regex UtcStamp=new(
        @"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|\+00:00)\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly string[] Flags=["authorizationVerified","originContentVerified","executionAuthorized","tradingAuthorized"];

    internal static void Map(WebApplication app)=>app.MapGet(Path,ForwardAsync);

    private static async Task<IResult> ForwardAsync(HttpContext context,IHttpClientFactory factory)
    {
        context.Response.Headers.CacheControl="no-store";
        var raw=context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(raw is null||raw.Length>150||context.Request.Path.Value!=Path||
            context.Request.ContentLength>0||context.Request.Headers.TransferEncoding.Count>0)
            return Results.NotFound();
        var match=CanonicalTarget.Match(raw);
        if(!match.Success||!int.TryParse(match.Groups[2].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var limit)||limit>500)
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
                using var doc=JsonDocument.Parse(bytes.AsMemory(0,count),new JsonDocumentOptions{MaxDepth=8});
                if(!ValidReceipt(doc.RootElement,match.Groups[1].Value,limit,DateTimeOffset.UtcNow))
                    return Unavailable();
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

    // Cookie names are case-sensitive. Reject duplicate or ambiguous spellings
    // rather than silently choosing one. Never copy caller Cookie headers whole.
    internal static bool TrySession(HttpRequest request,out string session)
    {
        session="";
        foreach(var header in request.Headers.Cookie)
        {
            if(header is null)continue;
            foreach(var pair in header.Split(';'))
            {
                var part=pair.Trim();
                var equal=part.IndexOf('=');
                var name=equal<0?part:part[..equal];
                if(!string.Equals(name.Trim(),"RAC.Session",StringComparison.OrdinalIgnoreCase))continue;
                if(name!="RAC.Session"||equal<0||session.Length!=0)return false;
                var value=part[(equal+1)..];
                if(value.Length is <1 or >8192||!value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.'))
                    return false;
                session=value;
            }
        }
        return session.Length>0;
    }

    private static bool ValidReceipt(JsonElement root,string department,int limit,DateTimeOffset now)
    {
        if(!Exact(root,["scope","status","current","receipt","receiptChanged",..Flags])||
            root.GetProperty("receiptChanged").ValueKind!=JsonValueKind.False||
            Flags.Any(flag=>root.GetProperty(flag).ValueKind!=JsonValueKind.False))
            return false;
        var scope=root.GetProperty("scope");
        if(!Exact(scope,["kind","id"])||String(scope,"kind")!="DEPARTMENT"||String(scope,"id")!=department)
            return false;
        if(!TryStamp(root.GetProperty("current"),limit,out var current)||current is null||
            current.Observed>now||now-current.Observed>=Freshness)return false;
        var status=String(root,"status");
        var receipt=root.GetProperty("receipt");
        if(status=="NO_RECEIPT")return receipt.ValueKind==JsonValueKind.Null;
        if(status is not ("MATCH" or "CHANGED")||
            !TryStamp(receipt,500,out var previous)||previous is null||previous.Observed>current.Observed)return false;
        return status=="MATCH"
            ?previous.Digest==current.Digest&&previous.Count==current.Count
            :previous.Digest!=current.Digest;
    }

    private sealed record Stamp(string Digest,int Count,DateTimeOffset Observed);
    private static bool TryStamp(JsonElement element,int max,out Stamp? result)
    {
        result=null;
        if(!Exact(element,["originSha256","memberCount","observedUtc"])||
            String(element,"originSha256") is not {Length:64} hash||
            !hash.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F')||
            String(element,"observedUtc") is not {Length:>=20 and <=33} utc||!UtcStamp.IsMatch(utc)||
            !element.GetProperty("observedUtc").TryGetDateTimeOffset(out var observed)||
            observed==default||observed.Offset!=TimeSpan.Zero)return false;
        var count=element.GetProperty("memberCount");
        if(count.ValueKind!=JsonValueKind.Number||!count.TryGetInt32(out var amount)||amount<0||amount>max)
            return false;
        result=new(hash,amount,observed);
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
