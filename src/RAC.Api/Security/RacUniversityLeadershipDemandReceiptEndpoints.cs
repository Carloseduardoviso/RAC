using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;

namespace RAC.Api.Security;

internal static partial class RacUniversityCurriculumEndpoints
{
    private const string LeadershipReceiptPath="/api/admin/university/leadership-demand-receipts";
    private const int MaxLeadershipReceiptBody=512;

    private static async Task<IResult> CaptureLeadershipDemandAsync(HttpContext http,IDbContextFactory<RacDbContext> factory,CancellationToken ct)
    {
        if(http.Features.Get<IHttpRequestFeature>()?.RawTarget!=LeadershipReceiptPath||
            http.Request.Path.Value!=LeadershipReceiptPath||
            http.Request.ContentLength is not (>=1 and <=MaxLeadershipReceiptBody)||
            http.Request.Headers.TransferEncoding.Count>0||http.Request.Headers.ContentEncoding.Count>0||
            !MediaTypeHeaderValue.TryParse(http.Request.ContentType,out var contentType)||
            !string.Equals(contentType.MediaType,"application/json",StringComparison.OrdinalIgnoreCase)||
            contentType.Parameters.Any(p=>!string.Equals(p.Name,"charset",StringComparison.OrdinalIgnoreCase)||
                !string.Equals(p.Value,"utf-8",StringComparison.OrdinalIgnoreCase))||
            contentType.Parameters.Count>1)
            return Results.BadRequest();
        // Defense in depth: the existing middleware already checks unsafe methods.
        var csrf=http.Request.Headers[RacAuthentication.CsrfHeader];
        if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);

        var bytes=new byte[(int)http.Request.ContentLength!.Value];
        int direct=0,outstanding=0;bool acknowledged=false;
        try
        {
            await http.Request.Body.ReadExactlyAsync(bytes,ct);
            using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=2});
            if(doc.RootElement.ValueKind!=JsonValueKind.Object)return Results.BadRequest();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var property in doc.RootElement.EnumerateObject())
            {
                if(!seen.Add(property.Name))return Results.BadRequest();
                switch(property.Name)
                {
                    case "maxDirectReports":
                        if(!CanonicalThreshold(property.Value,out direct))return Results.BadRequest();
                        break;
                    case "maxOutstandingTasks":
                        if(!CanonicalThreshold(property.Value,out outstanding))return Results.BadRequest();
                        break;
                    case "captureAcknowledged":
                        if(property.Value.ValueKind!=JsonValueKind.True)return Results.BadRequest();
                        acknowledged=true;
                        break;
                    default:return Results.BadRequest();
                }
            }
            if(seen.Count!=3||!acknowledged||direct==0||outstanding==0)return Results.BadRequest();
        }
        catch(JsonException){return Results.BadRequest();}
        catch(IOException) when(!ct.IsCancellationRequested){return Results.BadRequest();}
        finally{Array.Clear(bytes);}

        try
        {
            var receipt=await new RacOrganizationLeadershipDemandArchive(factory).RecordForOwnerAsync(http.User,direct,outstanding,ct);
            // Only receipt digest, thresholds and aggregate counts. No leader
            // identity, archive JSON, actor, reservation details or approval.
            return Results.Ok(new{
                evidenceSha256=receipt.EvidenceSha256,created=receipt.Created,
                maxDirectReports=direct,maxOutstandingTasks=outstanding,
                leaderCount=receipt.LeaderCount,outstandingTaskCount=receipt.OutstandingTaskCount,
                overloadedLeaderCount=receipt.OverloadedLeaderCount,status="DECLARED_THRESHOLDS_METADATA_ONLY",
                availabilityVerified=false,registrationAuthorized=false,trainingAuthorized=false,
                certificationAuthorized=false,activationAuthorized=false,tradingAuthorized=false
            });
        }
        catch(UnauthorizedAccessException){return Results.StatusCode(StatusCodes.Status403Forbidden);}
        catch(Exception ex) when((ex is SqlException or TimeoutException or InvalidOperationException or ArgumentException)&&!ct.IsCancellationRequested)
        {return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);}
    }
    private static bool CanonicalThreshold(JsonElement value,out int threshold)
    {
        threshold=0;
        if(value.ValueKind!=JsonValueKind.Number)return false;
        var raw=value.GetRawText();
        return raw.Length is >=1 and <=4&&raw[0]!='0'&&raw.All(char.IsAsciiDigit)&&
            int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out threshold)&&threshold is >=1 and <=1000;
    }
}
