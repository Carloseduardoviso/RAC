using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacCollectiveQuantitativeIdentityTests
{
    [Theory]
    [InlineData("valid",true)]
    [InlineData("configuration",false)]
    [InlineData("execution",false)]
    [InlineData("source",false)]
    [InlineData("month",false)]
    [InlineData("engine",false)]
    [InlineData("parameters",false)]
    public void ChecksExistingIdentityRules(string change,bool expected)
    {
        var row=ResearchExperimentPlan.Build(["ABCUSDT"])[0];
        var month=new DateOnly(2026,5,1);
        var hash=new string('A',64);
        var record=new ResearchQuantitativeExecutionRecord{
            ConfigurationId=ResearchExperimentIdentity.Create(row),
            ExecutionId=ResearchExperimentExecutionIdentity.Create(row,hash,month,"REPLAY_V1"),
            SourceSha256=hash,Symbol=row.Symbol,Month=month,EngineVersion="REPLAY_V1",
            ParametersJson=JsonSerializer.Serialize(row.Parameters)};
        switch(change)
        {
            case "configuration": record.ConfigurationId="invalid"; break;
            case "execution": record.ExecutionId="invalid"; break;
            case "source": record.SourceSha256=new string('B',64); break;
            case "month": record.Month=month.AddMonths(1); break;
            case "engine": record.EngineVersion="REPLAY_V2"; break;
            case "parameters": record.ParametersJson="invalid"; break;
        }
        Assert.Equal(expected,RacCollectiveQuantitativeIdentity.Verify(record));
    }
}
