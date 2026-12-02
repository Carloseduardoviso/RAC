using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacCollectiveQuantitativeResultTests
{
    [Theory]
    [InlineData("valid",true)]
    [InlineData("loss",false)]
    [InlineData("drawdown",false)]
    [InlineData("wins",false)]
    [InlineData("costs",false)]
    [InlineData("factor",false)]
    [InlineData("missing",false)]
    [InlineData("duplicate",false)]
    [InlineData("malformed",false)]
    public void RejectsInvalidResultStructureAndRanges(string scenario,bool expected)
    {
        var row=ResearchExperimentPlan.Build(["ABCUSDT"])[0];
        var month=new DateOnly(2026,5,1);
        var hash=new string('A',64);
        var result=new ResearchExperimentReplay.Result(2,1,5,3,2,1,false);
        result=scenario switch
        {
            "loss"=>result with {NetPct=-101},
            "drawdown"=>result with {DrawdownPct=101},
            "wins"=>result with {Wins=6},
            "costs"=>result with {Costs=-1},
            "factor"=>result with {ProfitFactor=-1},
            _=>result
        };
        var record=new ResearchQuantitativeExecutionRecord{
            ConfigurationId=ResearchExperimentIdentity.Create(row),
            ExecutionId=ResearchExperimentExecutionIdentity.Create(row,hash,month,"REPLAY_V1"),
            SourceSha256=hash,Symbol=row.Symbol,Month=month,EngineVersion="REPLAY_V1",
            ParametersJson=JsonSerializer.Serialize(row.Parameters),
            ResultJson=JsonSerializer.Serialize(result)};
        if(scenario=="missing") record.ResultJson="{}";
        if(scenario=="duplicate") record.ResultJson=record.ResultJson.Insert(1,"\"Trades\":5,");
        if(scenario=="malformed") record.ResultJson="{";
        Assert.Equal(expected,RacCollectiveQuantitativeResult.Verify(record));
    }
}
