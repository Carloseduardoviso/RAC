using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacArchiveLiveFactAttribute : FactAttribute
{
    public RacArchiveLiveFactAttribute()
    {
        if(Environment.GetEnvironmentVariable("RAC_ARCHIVE_LIVE_CHECK")!="1")
            Skip="Public archive verification requires RAC_ARCHIVE_LIVE_CHECK=1.";
    }
}

public sealed class RacCollectiveArchiveLiveTests
{
    [RacArchiveLiveFact]
    public async Task PublicArchiveReproducesResearchResult()
    {
        using var http=RacResearchHttpTransport.CreateClient();
        var client=new GabrielPublicArchiveClient(http);
        var row=ResearchExperimentPlan.Build(["BTCUSDT"])[0];
        var month=new DateOnly(2026,5,1);
        var archive=await client.ReadAsync(row.Symbol,month.Year,month.Month,default);
        var data=GabrielHistoricalArchiveReader.Read(row.Symbol,month.Year,month.Month,archive.Bytes,archive.Sha256);
        Assert.Equal(31*1440,data.Count);
        var engine=ResearchExperimentReplay.HistoricalEngineVersion;
        var result=ResearchExperimentReplay.Run(data,row.Parameters);
        var record=new ResearchQuantitativeExecutionRecord{
            ConfigurationId=ResearchExperimentIdentity.Create(row),
            ExecutionId=ResearchExperimentExecutionIdentity.Create(row,archive.Sha256,month,engine),
            SourceSha256=archive.Sha256,Symbol=row.Symbol,Month=month,EngineVersion=engine,
            ParametersJson=JsonSerializer.Serialize(row.Parameters),ResultJson=JsonSerializer.Serialize(result)};
        Assert.True(await new RacCollectivePublicReplay(client).VerifyAsync(record,default));
    }
}
