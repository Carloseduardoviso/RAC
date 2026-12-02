using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.Infrastructure;

// Bibliographic lookup only. Use a dedicated client without redirects or cookies.
internal sealed class RacCrossrefDoiReader(HttpClient http)
{
    internal async Task<CrossrefPublicationMetadata.Publication?> ReadAsync(string doi,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(string.IsNullOrWhiteSpace(doi) || doi.Length>255 ||
            !Regex.IsMatch(doi,@"\A10\.[0-9]{4,9}/[^\s\p{C}]+\z",
                RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100))) return null;
        var endpoint=new Uri("https://api.crossref.org/works/"+Uri.EscapeDataString(doi));
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,endpoint);
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            if(!response.IsSuccessStatusCode || response.RequestMessage?.RequestUri!=endpoint) return null;
            await using var stream=await response.Content.ReadAsStreamAsync(timeout.Token);
            using var reader=new StreamReader(stream);
            var buffer=new char[500001];
            var count=await reader.ReadBlockAsync(buffer.AsMemory(),timeout.Token);
            if(count>500000) return null;
            using var doc=JsonDocument.Parse(new string(buffer,0,count));
            if(doc.RootElement.ValueKind!=JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("message",out var item) ||
                item.ValueKind!=JsonValueKind.Object) return null;
            var wrapped="{\"message\":{\"items\":["+item.GetRawText()+"]}}";
            var publication=CrossrefPublicationMetadata.Parse(wrapped).SingleOrDefault();
            return publication is not null && string.Equals(publication.Doi,doi,StringComparison.OrdinalIgnoreCase)
                ?publication:null;
        }
        catch(HttpRequestException){return null;}
        catch(IOException){return null;}
        catch(JsonException){return null;}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return null;}
    }
}
