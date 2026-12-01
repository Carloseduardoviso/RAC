using RAC.Infrastructure;
using RAC.Application;
using System.Net;
using System.Security.Cryptography;
namespace RAC.Tests;
public sealed class GabrielPublicArchiveClientTests
{
    private sealed class Handler(bool corrupt):HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            Assert.Equal(HttpMethod.Get,request.Method);
            Assert.Equal("data.binance.vision",request.RequestUri!.Host);
            Assert.Null(request.Headers.Authorization);
            byte[] bytes=[1,2,3];
            var hash=Convert.ToHexString(SHA256.HashData(bytes));
            var content=request.RequestUri.AbsolutePath.EndsWith(".CHECKSUM")?
                (HttpContent)new StringContent(hash+"  "+request.RequestUri.AbsolutePath.Split('/').Last().Replace(".CHECKSUM","")+"\n"):
                new ByteArrayContent(corrupt?new byte[]{4}:bytes);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=content});
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ValidatesPublicChecksum(bool corrupt)
    {
        using var handler=new Handler(corrupt);
        using var http=new HttpClient(handler);
        var client=new GabrielPublicArchiveClient(http);
        if(corrupt) await Assert.ThrowsAsync<InvalidDataException>(()=>client.ReadAsync("ABCUSDT",2026,5,default));
        else Assert.Equal(new byte[]{1,2,3},(await client.ReadAsync("ABCUSDT",2026,5,default)).Bytes);
        Assert.Equal(2,handler.Calls);
    }
    [Fact]
    public async Task IndependentArchiveRequiresCompletedMonth()
    {
        using var handler=new Handler(false);
        using var http=new HttpClient(handler);
        var client=new GabrielPublicArchiveClient(http);
        var window=IndependentResearchWindow.V2;
        var month=window.Start;
        var end=new DateTimeOffset(2027,2,1,0,0,0,TimeSpan.Zero);
        await Assert.ThrowsAsync<ArgumentException>(async ()=>await client.ReadIndependentAsync("ABCUSDT",month,window,end.AddTicks(-1),default));
        await Assert.ThrowsAsync<ArgumentException>(async ()=>await client.ReadIndependentAsync("ABCUSDT",month.AddMonths(-1),window,end,default));
        Assert.Equal(0,handler.Calls);
        Assert.Equal(new byte[]{1,2,3},(await client.ReadIndependentAsync("ABCUSDT",month,window,end,default)).Bytes);
        Assert.Equal(2,handler.Calls);
    }
}
