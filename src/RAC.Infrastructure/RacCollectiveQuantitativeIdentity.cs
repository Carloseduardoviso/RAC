using RAC.Application;
using RAC.Domain;
using System.Text.Json;

namespace RAC.Infrastructure;

// Checks stored execution identity and configuration, not independent result authenticity.
internal static class RacCollectiveQuantitativeIdentity
{
    internal static bool Verify(ResearchQuantitativeExecutionRecord record)
    {
        try
        {
            // A recomputed digest for an unregistered engine is not supported evidence.
            ResearchEngineCatalog.Resolve(record.EngineVersion);
            var parameters=JsonSerializer.Deserialize<ResearchBacktestParameters.Experiment>(record.ParametersJson);
            if(parameters is null) return false;
            var row=new ResearchExperimentPlan.Row(record.Symbol,parameters);
            return string.Equals(record.ConfigurationId,ResearchExperimentIdentity.Create(row),StringComparison.Ordinal)
                && string.Equals(record.ExecutionId,ResearchExperimentExecutionIdentity.Create(row,record.SourceSha256,record.Month,record.EngineVersion),StringComparison.Ordinal);
        }
        catch(ArgumentException) { return false; }
        catch(JsonException) { return false; }
    }
}
