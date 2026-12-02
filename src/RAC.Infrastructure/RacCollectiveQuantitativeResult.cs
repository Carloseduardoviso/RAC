using RAC.Application;
using RAC.Domain;
using System.Text.Json;

namespace RAC.Infrastructure;

// Validates stored result structure and ranges, not the authenticity of the replay.
internal static class RacCollectiveQuantitativeResult
{
    internal static bool Verify(ResearchQuantitativeExecutionRecord record)
    {
        if(!RacCollectiveQuantitativeIdentity.Verify(record)) return false;
        try
        {
            using var document=JsonDocument.Parse(record.ResultJson);
            var root=document.RootElement;
            if(root.ValueKind!=JsonValueKind.Object) return false;
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var field in root.EnumerateObject())
                if(!names.Add(field.Name)) return false;
            if(!names.SetEquals(new[]{"NetPct","DrawdownPct","Trades","Wins","ProfitFactor","Costs","Unresolved"})) return false;
            var result=JsonSerializer.Deserialize<ResearchExperimentReplay.Result>(record.ResultJson);
            return result is not null && result.NetPct>=-100 && result.DrawdownPct>=0 && result.DrawdownPct<=100
                && result.Trades>=0 && result.Wins>=0 && result.Wins<=result.Trades
                && result.Costs>=0 && !(result.ProfitFactor<0);
        }
        catch(JsonException) { return false; }
        catch(ArgumentException) { return false; }
    }
}
