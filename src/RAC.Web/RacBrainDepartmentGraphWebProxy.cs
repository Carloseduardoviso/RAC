using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;

/// <summary>Only the scoped, consultive registry graph; the API authenticates the
/// browser session and rechecks the owner's SQL role and session.</summary>
internal static class RacBrainDepartmentGraphWebProxy
{
    private const string Path="/api/admin/brain/department-graph";
    private const int MaximumBytes=1024*1024;
    private static readonly TimeSpan Deadline=TimeSpan.FromSeconds(45);
    private static readonly Regex CanonicalTarget=new(
        @"\A/api/admin/brain/department-graph\?departmentId=([a-z0-9][a-z0-9-]{0,79})&limit=([1-9][0-9]{0,2})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly Regex MemberId=new(
        @"\Aagent-[a-z0-9][a-z0-9_.-]{0,79}\z",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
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
        if(!context.Request.Cookies.TryGetValue("RAC.Session",out var session)||
            session.Length is <1 or >8192||
            !session.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.'))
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
            if(status!=200)return Results.StatusCode(status is 400 or 401 or 403 or 404 ? status : 503);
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
                using var doc=JsonDocument.Parse(bytes.AsMemory(0,count),new JsonDocumentOptions{MaxDepth=12});
                // All levels are validated with exact keys, value types, fixed registry
                // vocabulary, scoped IDs, bounded membership and equal provenance.
                // Return a detached element only after validation; never stream raw bytes.
                if(!ValidGraph(doc.RootElement,match.Groups[1].Value,limit,DateTimeOffset.UtcNow))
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

    private static bool ValidGraph(JsonElement graph,string department,int limit,DateTimeOffset now)
    {
        if(!Exact(graph,["scope","status","nodes","relations","snapshotSha256",..Flags])||
            String(graph,"status")!="SCOPED_METADATA_ONLY"||!Digest(String(graph,"snapshotSha256"))||
            Flags.Any(flag=>graph.GetProperty(flag).ValueKind!=JsonValueKind.False))
            return false;
        var scope=graph.GetProperty("scope");
        if(!Exact(scope,["kind","id"])||String(scope,"kind")!="DEPARTMENT"||String(scope,"id")!=department)
            return false;
        var nodes=graph.GetProperty("nodes");var edges=graph.GetProperty("relations");
        if(nodes.ValueKind!=JsonValueKind.Array||edges.ValueKind!=JsonValueKind.Array||
            nodes.GetArrayLength() is <1||nodes.GetArrayLength()>limit+1||
            edges.GetArrayLength()!=nodes.GetArrayLength()-1)return false;
        var departmentNode="department-"+department;
        var members=new HashSet<string>(StringComparer.Ordinal);
        bool foundDepartment=false;
        Provenance? common=null;
        foreach(var node in nodes.EnumerateArray())
        {
            if(!Exact(node,["id","type","provenance"]))return false;
            var id=String(node,"id");
            if(id==departmentNode&&String(node,"type")=="DEPARTMENT"&&!foundDepartment)
                foundDepartment=true;
            else if(id is null||String(node,"type")!="AGENT"||!MemberId.IsMatch(id)||!members.Add(id))
                return false;
            var provenance=node.GetProperty("provenance");
            if(provenance.ValueKind!=JsonValueKind.Array||provenance.GetArrayLength()!=1||
                !TryProvenance(provenance[0],departmentNode,now,out var parsed))return false;
            common??=parsed;
            if(common!=parsed)return false;
        }
        if(!foundDepartment||common is null||members.Count!=edges.GetArrayLength())return false;
        foreach(var edge in edges.EnumerateArray())
        {
            if(!Exact(edge,["fromId","toId","type","basis","provenance"])||
                String(edge,"fromId") is not { } from||!members.Remove(from)||String(edge,"toId")!=departmentNode||
                String(edge,"type")!="MEMBER_OF"||String(edge,"basis")!="DECLARED_FACT"||
                !TryProvenance(edge.GetProperty("provenance"),departmentNode,now,out var proof)||proof!=common)
                return false;
        }
        return members.Count==0;
    }

    private sealed record Provenance(string OriginSha256,string BundleSha256,DateTimeOffset ObservedUtc,DateTimeOffset ExpiresUtc);

    private static bool TryProvenance(JsonElement p,string departmentNode,DateTimeOffset now,out Provenance? value)
    {
        value=null;
        if(!Exact(p,["sourceId","originType","originReference","originSha256","bundleSha256","observedUtc","expiresUtc"])||
            String(p,"sourceId")!="organization-registry"||String(p,"originType")!="REGISTRY"||
            String(p,"originReference")!=departmentNode||
            String(p,"originSha256") is not { } origin||!Digest(origin)||
            String(p,"bundleSha256") is not { } bundle||!Digest(bundle))return false;
        var observed=p.GetProperty("observedUtc");var expires=p.GetProperty("expiresUtc");
        if(observed.ValueKind!=JsonValueKind.String||expires.ValueKind!=JsonValueKind.String||
            !observed.TryGetDateTimeOffset(out var start)||!expires.TryGetDateTimeOffset(out var end)||
            start.Offset!=TimeSpan.Zero||end.Offset!=TimeSpan.Zero||start>now||end<=now||
            end-start!=TimeSpan.FromMinutes(1))return false;
        value=new(origin,bundle,start,end);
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
    private static bool Digest(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
}
