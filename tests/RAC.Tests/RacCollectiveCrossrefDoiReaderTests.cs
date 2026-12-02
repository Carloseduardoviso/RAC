using System.Net;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveCrossrefDoiReaderTests
{
    private sealed class Handler(string scenario):HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            Assert.Equal(HttpMethod.Get,request.Method);
            Assert.Equal("api.crossref.org",request.RequestUri!.Host);
            Assert.Null(request.Headers.Authorization);
            var doi=scenario=="mismatch"?"10.1234/other":"10.1234/sample";
            var content=scenario=="json"?"{":scenario=="large"?new string('x',500001):
                System.Text.Json.JsonSerializer.Serialize(new{message=new{DOI=doi,title=new[]{"Study of drawdown"}}});
            return Task.FromResult(new HttpResponseMessage(scenario=="http"?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK)
            {
                RequestMessage=request,Content=new StringContent(content)
            });
        }
    }

    [Theory]
    [InlineData("valid",true,1)]
    [InlineData("mismatch",false,1)]
    [InlineData("json",false,1)]
    [InlineData("large",false,1)]
    [InlineData("http",false,1)]
    [InlineData("invalid",false,0)]
    public async Task ReadsOnlyMatchingBibliographicMetadata(string scenario,bool expected,int calls)
    {
        using var handler=new Handler(scenario);
        using var http=new HttpClient(handler);
        var reader=new RacCrossrefDoiReader(http);
        var result=await reader.ReadAsync(scenario=="invalid"?"https://example.org":"10.1234/sample",default);
        Assert.Equal(expected,result is not null);
        if(result is not null) Assert.Equal("Study of drawdown",result.Title);
        Assert.Equal(calls,handler.Calls);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>reader.ReadAsync("10.1234/sample",new CancellationToken(true)));
        Assert.Equal(calls,handler.Calls);
    }
}
