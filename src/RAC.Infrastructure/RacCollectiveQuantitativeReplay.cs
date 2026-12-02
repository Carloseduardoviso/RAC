using RAC.Application;
using RAC.Domain;
using System.Text.Json;

namespace RAC.Infrastructure;

// Reproduces the stored result using the supplied historical archive.
// Does not certify independent archive provenance or authorize sharing.
internal static class RacCollectiveQuantitativeReplay
{
    internal static bool Verify(ResearchQuantitativeExecutionRecord record,byte[] archive,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(record.EngineVersion!=ResearchExperimentReplay.HistoricalEngineVersion ||
            !RacCollectiveQuantitativeResult.Verify(record)) return false;
        try
        {
            var parameters=JsonSerializer.Deserialize<ResearchBacktestParameters.Experiment>(record.ParametersJson);
            var expected=JsonSerializer.Deserialize<ResearchExperimentReplay.Result>(record.ResultJson);
            if(parameters is null || expected is null) return false;
            var data=GabrielHistoricalArchiveReader.Read(record.Symbol,record.Month.Year,record.Month.Month,archive,record.SourceSha256);
            ct.ThrowIfCancellationRequested();
            return ResearchExperimentReplay.Run(data,parameters,ct:ct)==expected;
        }
        catch(InvalidDataException) { return false; }
        catch(ArgumentException) { return false; }
        catch(JsonException) { return false; }
        catch(FormatException) { return false; }
        catch(OverflowException) { return false; }
    }
}
