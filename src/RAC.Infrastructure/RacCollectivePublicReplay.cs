using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

// Explicit research-only verification using the existing public archive client.
internal sealed class RacCollectivePublicReplay(GabrielPublicArchiveClient client)
{
    internal async Task<bool> VerifyAsync(ResearchQuantitativeExecutionRecord record,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(record.EngineVersion!=ResearchExperimentReplay.HistoricalEngineVersion ||
            record.Month.Year!=2026 || record.Month.Month is <5 or >10 ||
            !RacCollectiveQuantitativeResult.Verify(record)) return false;
        try
        {
            var archive=await client.ReadAsync(record.Symbol,record.Month.Year,record.Month.Month,ct);
            return string.Equals(archive.Sha256,record.SourceSha256,StringComparison.OrdinalIgnoreCase)
                && RacCollectiveQuantitativeReplay.Verify(record,archive.Bytes,ct);
        }
        catch(InvalidDataException) { return false; }
        catch(HttpRequestException) { ct.ThrowIfCancellationRequested(); return false; }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested) { return false; }
    }
}
