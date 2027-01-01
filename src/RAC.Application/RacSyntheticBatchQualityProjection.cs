using System.Text.Json;

namespace RAC.Application;

/// <summary>Exports only the aggregate projection of a manually selected fictional fixture.
/// The output neither validates real quality/provenance nor authorizes any disposition.</summary>
public static class RacSyntheticBatchQualityProjection
{
    public static bool ExportJson(Stream input,Stream destination)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(destination);
        if(ReferenceEquals(input,destination)||!destination.CanWrite||
            destination.CanSeek&&(destination.Length!=0||destination.Position!=0))
            throw new ArgumentException("Use a separate empty fictional projection destination.",nameof(destination));

        var report=RacSyntheticBatchQualityReportSource.BuildFromFixture(input);
        var batch=report.Batch;
        // Explicit projection; never serialize the input fixture, declarations or row identities.
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new
        {
            SchemaVersion=1,
            DocumentType="SYNTHETIC_BATCH_QUALITY_PROJECTION",
            Scope="SYNTHETIC_ONLY",
            batch.Status,
            batch.EvidenceSha256,
            batch.SourceAuthenticityVerified,
            batch.DataQualityVerified,
            batch.QuarantineExecuted,
            batch.ExecutionAuthorized,
            Metrics=report.Metrics.Select(row=>new
            {
                row.Environment,row.Portfolio,row.Period,
                Category=row.Metric.Category.ToString(),
                row.Metric.Name,row.Metric.Unit,row.Value,row.EvidenceSha256
            })
        },new JsonSerializerOptions{WriteIndented=true,NewLine="\n"});
        destination.Write(bytes);
        return batch.Status=="VALIDATED_SYNTHETIC_BATCH_ONLY";
    }
}
