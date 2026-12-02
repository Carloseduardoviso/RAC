using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacCollectivePublicReplayTests
{
    private sealed class Handler(byte[] archive,string scenario):HttpMessageHandler
    {
        public int Calls;
        public CancellationTokenSource? CallerCancellation;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            Assert.Equal(HttpMethod.Get,request.Method);
            Assert.Equal("data.binance.vision",request.RequestUri!.Host);
            Assert.Null(request.Headers.Authorization);
            if(scenario=="caller-cancel") { CallerCancellation!.Cancel(); throw new OperationCanceledException(ct); }
            if(scenario=="timeout") throw new TaskCanceledException("Synthetic transport timeout");
            if(scenario=="http") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            var name="ABCUSDT-1m-2026-05.zip";
            var checksum=request.RequestUri.AbsolutePath.EndsWith(".CHECKSUM");
            var hash=Convert.ToHexString(SHA256.HashData(archive));
            HttpContent content=checksum
                ? new StringContent(hash+"  "+name)
                : new ByteArrayContent(scenario=="corrupt"?new byte[]{1,2,3}:archive);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=content});
        }
    }

    [Theory]
    [InlineData("valid",true,2)]
    [InlineData("hash",false,2)]
    [InlineData("corrupt",false,2)]
    [InlineData("result",false,2)]
    [InlineData("http",false,1)]
    [InlineData("timeout",false,1)]
    [InlineData("caller-cancel",false,1)]
    [InlineData("period",false,0)]
    [InlineData("engine",false,0)]
    public async Task VerifiesPublicReplayWithoutTradingAccess(string scenario,bool expected,int calls)
    {
        var row=ResearchExperimentPlan.Build(["ABCUSDT"])[0];
        var month=new DateOnly(2026,scenario=="period"?4:5,1);
        const int count=31*1440;
        using var stream=new MemoryStream();
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
        using(var writer=new StreamWriter(zip.CreateEntry("ABCUSDT-1m-2026-05.csv").Open()))
        {
            var start=new DateTimeOffset(2026,5,1,0,0,0,TimeSpan.Zero).ToUnixTimeMilliseconds()*1000;
            for(var i=0;i<count;i++)
            {
                var t=start+i*60000000L;
                writer.WriteLine(FormattableString.Invariant($"{t},100,100,100,100,10000,{t+59999999},1000000,1,0,0,0"));
            }
        }
        var archive=stream.ToArray();
        var hash=scenario=="hash"?new string('0',64):Convert.ToHexString(SHA256.HashData(archive));
        var engine=scenario=="engine"?"REPLAY_V2":ResearchExperimentReplay.HistoricalEngineVersion;
        var result=ResearchExperimentReplay.Run(Enumerable.Repeat(new ResearchExperimentReplay.Minute(100,100,1000000),count).ToArray(),row.Parameters);
        if(scenario=="result") result=result with {NetPct=result.NetPct+1};
        var record=new ResearchQuantitativeExecutionRecord{
            ConfigurationId=ResearchExperimentIdentity.Create(row),
            ExecutionId=ResearchExperimentExecutionIdentity.Create(row,hash,month,engine),
            SourceSha256=hash,Symbol=row.Symbol,Month=month,EngineVersion=engine,
            ParametersJson=JsonSerializer.Serialize(row.Parameters),ResultJson=JsonSerializer.Serialize(result)};
        using var handler=new Handler(archive,scenario);
        using var http=new HttpClient(handler);
        var verifier=new RacCollectivePublicReplay(new GabrielPublicArchiveClient(http));
        using var caller=new CancellationTokenSource();
        handler.CallerCancellation=caller;
        if(scenario=="caller-cancel")
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>verifier.VerifyAsync(record,caller.Token));
        else Assert.Equal(expected,await verifier.VerifyAsync(record,default));
        Assert.Equal(calls,handler.Calls);
        await Assert.ThrowsAsync<OperationCanceledException>(()=>verifier.VerifyAsync(record,new CancellationToken(true)));
        Assert.Equal(calls,handler.Calls);
    }
}
