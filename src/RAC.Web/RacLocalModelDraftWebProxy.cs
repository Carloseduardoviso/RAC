using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;

/// <summary>Purpose-specific draft proxy. The API remains the owner and authorization authority;
/// no configuration, model lookup or generic forwarding.</summary>
internal static class RacLocalModelDraftWebProxy
{
    private const string Path="/api/admin/local-model-drafts";
    private const string HistoryPath=Path+"/history";
    private const int MaxBody=8192;
    private const int MaxResponse=128*1024;
    private const int PageSize=20;
    private const string Csrf="X-RAC-CSRF";
    private static readonly TimeSpan Deadline=TimeSpan.FromSeconds(15);
    private static readonly Regex NamePattern=new(@"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}:[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly Regex UtcPattern=new(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|\+00:00)\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly string[] ModelKeys=["name","task","qualityBasisPoints","latencyMilliseconds","contextTokens","capacitySlots"];
    private static readonly string[] ReceiptKeys=["id","revision","state","recordedUtc","activationAuthorized","tradingAuthorized"];
    private static readonly JsonDocumentOptions Strict=new(){MaxDepth=6,AllowDuplicateProperties=false};
    private sealed record Model(string name,string digest,string task,int qualityBasisPoints,int latencyMilliseconds,int contextTokens,int capacitySlots);
    private sealed record Declaration(string requestId,long expectedRevision,string operation,Model[] models);
    internal static void Map(WebApplication app)
    {
        app.MapGet(HistoryPath,ForwardAsync);
        app.MapPost(Path,ForwardAsync);
    }
    private static IResult Unavailable()=>Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    private static IResult Bad()=>Results.BadRequest();
    private static bool Exact(JsonElement data,string[] keys)=>data.ValueKind==JsonValueKind.Object&&
        data.EnumerateObject().Count()==keys.Length&&keys.All(k=>data.TryGetProperty(k,out _));
    private static string? String(JsonElement data,string key)=>data.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
    private static bool Number(JsonElement data,string key,int minimum,int maximum,out int n)
    {
        n=0;return data.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.Number&&v.TryGetInt32(out n)&&n>=minimum&&n<=maximum;
    }
    private static bool GuidCanonical(string? value)=>Guid.TryParseExact(value,"D",out var id)&&id!=Guid.Empty&&value==id.ToString("D");
    private static bool ValidName(string? value)=>value is not null&&NamePattern.IsMatch(value)&&!value.Contains("cloud",StringComparison.OrdinalIgnoreCase);
    private static bool ValidPin(string? value)=>value is {Length:64}&&value.All(c=>c is >= 'a' and <= 'f' or >= '0' and <= '9');
    private static bool ValidUtc(string? value)=>value is not null&&UtcPattern.IsMatch(value)&&DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,
        DateTimeStyles.None,out var stamp)&&stamp.Offset==TimeSpan.Zero&&stamp!=default&&stamp<=DateTimeOffset.UtcNow;
    private static bool JsonType(HttpRequest request)=>MediaTypeHeaderValue.TryParse(request.ContentType,out var type)&&
        string.Equals(type.MediaType,"application/json",StringComparison.OrdinalIgnoreCase)&&type.Parameters.Count<=1&&
        type.Parameters.All(p=>string.Equals(p.Name,"charset",StringComparison.OrdinalIgnoreCase)&&string.Equals(p.Value?.Trim('"'),"utf-8",StringComparison.OrdinalIgnoreCase));
    private static bool ValidModel(JsonElement row,bool privatePin,out string name)
    {
        name="";
        if(!Exact(row,privatePin?[..ModelKeys,"digest"]:ModelKeys)||String(row,"name") is not { } n||!ValidName(n)||
            String(row,"task")!="ANA_CHECKLIST"||!Number(row,"qualityBasisPoints",0,10000,out _)||
            !Number(row,"latencyMilliseconds",1,120000,out _)||!Number(row,"contextTokens",256,8192,out _)||
            !Number(row,"capacitySlots",0,1,out _)||(privatePin&&!ValidPin(String(row,"digest"))))return false;
        name=n;return true;
    }
    private static bool Models(JsonElement rows,bool archived,bool privatePin)
    {
        if(rows.ValueKind!=JsonValueKind.Array||rows.GetArrayLength()>16||(archived?rows.GetArrayLength()!=0:rows.GetArrayLength()==0))return false;
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var row in rows.EnumerateArray())
            if(!ValidModel(row,privatePin,out var name)||!names.Add(name))return false;
        return true;
    }
    private static Declaration? ParseDeclaration(JsonElement root)
    {
        if(!Exact(root,["requestId","expectedRevision","operation","models"])||
           String(root,"requestId") is not { } id||!GuidCanonical(id)||!Number(root,"expectedRevision",0,255,out var revision)||
           String(root,"operation") is not ("CREATE" or "REPLACE" or "ARCHIVE")||
           !Models(root.GetProperty("models"),String(root,"operation")=="ARCHIVE",true))return null;
        var models=root.GetProperty("models").EnumerateArray().Select(row=>new Model(
            String(row,"name")!,String(row,"digest")!,String(row,"task")!,row.GetProperty("qualityBasisPoints").GetInt32(),
            row.GetProperty("latencyMilliseconds").GetInt32(),row.GetProperty("contextTokens").GetInt32(),row.GetProperty("capacitySlots").GetInt32())).ToArray();
        return new(id,revision,String(root,"operation")!,models);
    }
    private static bool Receipt(JsonElement row,long expected,string? state,bool item)
    {
        var keys=item?(string[])[..ReceiptKeys,"models","measurementsVerified","licenseVerified"]:ReceiptKeys;
        if(!Exact(row,keys)||!GuidCanonical(String(row,"id"))||!Number(row,"revision",1,256,out var revision)||revision!=expected||
           !ValidUtc(String(row,"recordedUtc"))||row.GetProperty("activationAuthorized").ValueKind!=JsonValueKind.False||
           row.GetProperty("tradingAuthorized").ValueKind!=JsonValueKind.False||String(row,"state") is not ("DRAFT" or "ARCHIVED")||
           (state is not null&&String(row,"state")!=state))return false;
        return !item||(row.GetProperty("measurementsVerified").ValueKind==JsonValueKind.False&&
            row.GetProperty("licenseVerified").ValueKind==JsonValueKind.False&&Models(row.GetProperty("models"),String(row,"state")=="ARCHIVED",false));
    }
    private static bool History(JsonElement root,long after)
    {
        if(!Exact(root,["items","nextAfterRevision"]))return false;
        var rows=root.GetProperty("items");
        if(rows.ValueKind!=JsonValueKind.Array||rows.GetArrayLength()>PageSize)return false;
        var ids=new HashSet<string>(StringComparer.Ordinal);
        var expected=after;
        foreach(var row in rows.EnumerateArray())
            if(!Receipt(row,++expected,null,true)||!ids.Add(String(row,"id")!))return false;
        var next=root.GetProperty("nextAfterRevision");
        return rows.GetArrayLength()==PageSize&&expected<256?next.ValueKind==JsonValueKind.Number&&next.TryGetInt32(out var n)&&n==expected:
            next.ValueKind==JsonValueKind.Null;
    }

    private static async Task<IResult> ForwardAsync(HttpContext context,IHttpClientFactory factory)
    {
        context.Response.Headers.CacheControl="no-store";
        var raw=context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        var post=HttpMethods.IsPost(context.Request.Method);
        if(context.Request.Path.Value!=(post?Path:HistoryPath)||raw is null||
           context.Request.Headers.TransferEncoding.Count!=0||context.Request.Headers.ContentEncoding.Count!=0)return Results.NotFound();
        long after=0;
        if(post)
        {
            if(raw!=Path)return Results.NotFound();
        }
        else
        {
            if(!HttpMethods.IsGet(context.Request.Method)||context.Request.ContentLength>0||
               context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody==true)return Results.NotFound();
            if(raw!=HistoryPath)
            {
                var prefix=HistoryPath+"?after=";
                if(!raw.StartsWith(prefix,StringComparison.Ordinal)||raw.Length>prefix.Length+3||
                    !long.TryParse(raw.AsSpan(prefix.Length),NumberStyles.None,CultureInfo.InvariantCulture,out after)||
                    after is <0 or >256||raw!=prefix+after.ToString(CultureInfo.InvariantCulture))return Results.NotFound();
            }
        }
        if(!RacBrainDepartmentGraphReceiptWebProxy.TrySession(context.Request,out var session))return Results.StatusCode(StatusCodes.Status401Unauthorized);
        var csrf=context.Request.Headers[Csrf];
        if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);
        if(post&&(context.Request.ContentLength is not (>=1 and <=MaxBody)||!JsonType(context.Request)))return Bad();

        var caller=context.RequestAborted;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(caller);
        budget.CancelAfter(Deadline);var ct=budget.Token;
        Declaration? declaration=null;
        byte[]? outgoing=null;
        try
        {
            if(post)
            {
                var input=new byte[(int)context.Request.ContentLength!.Value];
                try
                {
                    await context.Request.Body.ReadExactlyAsync(input,ct);
                    using var doc=JsonDocument.Parse(input,Strict);
                    declaration=ParseDeclaration(doc.RootElement);
                    if(declaration is null)return Bad();
                    outgoing=JsonSerializer.SerializeToUtf8Bytes(declaration);
                    if(outgoing.Length>MaxBody)return Bad();
                }
                catch(JsonException){return Bad();}
                catch(IOException) when(!ct.IsCancellationRequested){return Bad();}
                finally{Array.Clear(input);}
            }
            ct.ThrowIfCancellationRequested();
            using var request=new HttpRequestMessage(post?HttpMethod.Post:HttpMethod.Get,raw);
            if(outgoing is not null)
            {
                request.Content=new ByteArrayContent(outgoing);
                request.Content.Headers.ContentType=new MediaTypeHeaderValue("application/json"){CharSet="utf-8"};
            }
            request.Headers.TryAddWithoutValidation("Cookie","RAC.Session="+session);
            request.Headers.TryAddWithoutValidation(Csrf,"1");
            using var response=await factory.CreateClient("RAC.Api").SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            ct.ThrowIfCancellationRequested();
            var status=(int)response.StatusCode;
            if(status!=200)return Results.StatusCode(status is 400 or 401 or 403 or 404 or 409 or 413 or 415?status:503);
            if(!string.Equals(response.Content.Headers.ContentType?.MediaType,"application/json",StringComparison.OrdinalIgnoreCase)||
                response.Content.Headers.ContentEncoding.Count!=0||response.Content.Headers.ContentLength>MaxResponse)return Unavailable();
            var bytes=new byte[MaxResponse+1];
            try
            {
                await using var stream=await response.Content.ReadAsStreamAsync(ct);
                int count=0;
                while(count<bytes.Length)
                {
                    var read=await stream.ReadAsync(bytes.AsMemory(count),ct);if(read==0)break;count+=read;
                }
                ct.ThrowIfCancellationRequested();
                if(count>MaxResponse)return Unavailable();
                using var doc=JsonDocument.Parse(bytes.AsMemory(0,count),Strict);
                if(post?!Receipt(doc.RootElement,declaration!.expectedRevision+1,declaration.operation=="ARCHIVE"?"ARCHIVED":"DRAFT",false):
                    !History(doc.RootElement,after))return Unavailable();
                ct.ThrowIfCancellationRequested();
                return Results.Json(doc.RootElement.Clone());
            }
            catch(JsonException){return Unavailable();}
            finally{Array.Clear(bytes);}
        }
        catch(HttpRequestException) when(!caller.IsCancellationRequested){return Unavailable();}
        catch(IOException) when(!caller.IsCancellationRequested){return Unavailable();}
        catch(OperationCanceledException) when(!caller.IsCancellationRequested){return Unavailable();}
        finally{if(outgoing is not null)Array.Clear(outgoing);}
    }
}
