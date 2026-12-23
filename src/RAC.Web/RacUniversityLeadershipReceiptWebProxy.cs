using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;

// Explicit, manually acknowledged capture of bounded registry/queue metadata.
// The API is the authority for owner authentication and the actual archive.
internal static partial class RacUniversityCurriculumWebProxy
{
    private const string LeadershipReceiptPath="/api/admin/university/leadership-demand-receipts";
    private const int MaxLeadershipBody=512;
    private const string LeadershipCsrf="X-RAC-CSRF";
    private static readonly string[] LeadershipFlags=["availabilityVerified","registrationAuthorized","trainingAuthorized",
        "certificationAuthorized","activationAuthorized","tradingAuthorized"];

    private static async Task<IResult> ForwardLeadershipCaptureAsync(HttpContext context,IHttpClientFactory factory)
    {
        context.Response.Headers.CacheControl="no-store";
        if(context.Features.Get<IHttpRequestFeature>()?.RawTarget!=LeadershipReceiptPath||
            context.Request.Path.Value!=LeadershipReceiptPath)return Results.NotFound();
        if(!TrySession(context,out var session))return Results.StatusCode(StatusCodes.Status401Unauthorized);
        var csrf=context.Request.Headers[LeadershipCsrf];
        if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);

        if(context.Request.ContentLength is not (>=1 and <=MaxLeadershipBody)||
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
        int direct=0,outstanding=0;
        var input=new byte[(int)context.Request.ContentLength!.Value];
        try
        {
            try
            {
                await context.Request.Body.ReadExactlyAsync(input,ct);
                using var doc=JsonDocument.Parse(input,new JsonDocumentOptions{MaxDepth=2});
                var data=doc.RootElement;
                if(!Exact(data,["maxDirectReports","maxOutstandingTasks","captureAcknowledged"])||
                    !CanonicalLeadershipThreshold(data.GetProperty("maxDirectReports"),out direct)||
                    !CanonicalLeadershipThreshold(data.GetProperty("maxOutstandingTasks"),out outstanding)||
                    data.GetProperty("captureAcknowledged").ValueKind!=JsonValueKind.True)return Results.BadRequest();
            }
            catch(JsonException){return Results.BadRequest();}
            catch(IOException) when(!ct.IsCancellationRequested){return Results.BadRequest();}
            finally{Array.Clear(input);}

            ct.ThrowIfCancellationRequested();
            // Re-serialize an allowlist, never forward raw input or arbitrary
            // headers. No retries: after send a timeout may still mean capture.
            using var request=new HttpRequestMessage(HttpMethod.Post,LeadershipReceiptPath)
            {
                Content=new StringContent(JsonSerializer.Serialize(new{maxDirectReports=direct,maxOutstandingTasks=outstanding,captureAcknowledged=true}),
                    Encoding.UTF8,"application/json")
            };
            request.Headers.TryAddWithoutValidation("Cookie",CookieName+"="+session);
            request.Headers.TryAddWithoutValidation(LeadershipCsrf,"1");

            using var response=await factory.CreateClient("RAC.Api").SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            ct.ThrowIfCancellationRequested();
            var status=(int)response.StatusCode;
            if(status!=200)return Results.StatusCode(status is 400 or 401 or 403 or 404?status:503);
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
                if(!ValidLeadershipReceipt(doc.RootElement,direct,outstanding))return Unavailable();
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

    private static bool CanonicalLeadershipThreshold(JsonElement value,out int threshold)
    {
        threshold=0;
        if(value.ValueKind!=JsonValueKind.Number)return false;
        var raw=value.GetRawText();
        return raw.Length is >=1 and <=4&&raw[0]!='0'&&raw.All(char.IsAsciiDigit)&&
            int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out threshold)&&threshold is >=1 and <=1000;
    }

    private static bool ValidLeadershipReceipt(JsonElement data,int direct,int outstanding)
    {
        return Exact(data,["evidenceSha256","created","maxDirectReports","maxOutstandingTasks","leaderCount","outstandingTaskCount","overloadedLeaderCount","status",..LeadershipFlags])&&
            String(data,"evidenceSha256") is {Length:64} hash&&hash.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F')&&
            data.GetProperty("created").ValueKind is JsonValueKind.True or JsonValueKind.False&&
            CanonicalLeadershipThreshold(data.GetProperty("maxDirectReports"),out var d)&&d==direct&&
            CanonicalLeadershipThreshold(data.GetProperty("maxOutstandingTasks"),out var o)&&o==outstanding&&
            BoundedNumber(data,"leaderCount",500,out var leaders)&&leaders>=3&&
            BoundedNumber(data,"outstandingTaskCount",500,out _)&&
            BoundedNumber(data,"overloadedLeaderCount",(int)leaders,out _)&&
            String(data,"status")=="DECLARED_THRESHOLDS_METADATA_ONLY"&&
            LeadershipFlags.All(flag=>data.GetProperty(flag).ValueKind==JsonValueKind.False);
    }
}
