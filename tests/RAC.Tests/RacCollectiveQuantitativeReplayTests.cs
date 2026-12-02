using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacCollectiveQuantitativeReplayTests
{
    [Theory]
    [InlineData("valid",true)]
    [InlineData("result",false)]
    [InlineData("incomplete",false)]
    [InlineData("hash",false)]
    [InlineData("engine",false)]
    public void ReproducesOnlyMatchingHistoricalResults(string scenario,bool expected)
    {
        var row=ResearchExperimentPlan.Build(["ABCUSDT"])[0];
        var month=new DateOnly(2026,5,1);
        var count=31*1440;
        using var stream=new MemoryStream();
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
        using(var writer=new StreamWriter(zip.CreateEntry("ABCUSDT-1m-2026-05.csv").Open()))
        {
            var start=new DateTimeOffset(2026,5,1,0,0,0,TimeSpan.Zero).ToUnixTimeMilliseconds()*1000;
            for(var i=0;i<(scenario=="incomplete"?count-1:count);i++)
            {
                var t=start+i*60000000L;
                writer.WriteLine(FormattableString.Invariant($"{t},100,100,100,100,10000,{t+59999999},1000000,1,0,0,0"));
            }
        }
        var archive=stream.ToArray();
        var hash=scenario=="hash"?new string('0',64):Convert.ToHexString(SHA256.HashData(archive));
        var engine=scenario=="engine"?"REPLAY_V2":ResearchExperimentReplay.HistoricalEngineVersion;
        var data=Enumerable.Repeat(new ResearchExperimentReplay.Minute(100,100,1000000),count).ToArray();
        var result=ResearchExperimentReplay.Run(data,row.Parameters);
        if(scenario=="result") result=result with {NetPct=result.NetPct+1};
        var record=new ResearchQuantitativeExecutionRecord{
            ConfigurationId=ResearchExperimentIdentity.Create(row),
            ExecutionId=ResearchExperimentExecutionIdentity.Create(row,hash,month,engine),
            SourceSha256=hash,Symbol=row.Symbol,Month=month,EngineVersion=engine,
            ParametersJson=JsonSerializer.Serialize(row.Parameters),ResultJson=JsonSerializer.Serialize(result)};
        Assert.Equal(expected,RacCollectiveQuantitativeReplay.Verify(record,archive,default));
        Assert.Throws<OperationCanceledException>(()=>RacCollectiveQuantitativeReplay.Verify(record,archive,new CancellationToken(true)));
    }
}
