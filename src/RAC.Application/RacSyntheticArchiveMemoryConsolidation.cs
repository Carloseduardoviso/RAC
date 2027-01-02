using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Archive = RAC.Application.RacSyntheticDocumentRevisionArchive;
using Query = RAC.Application.RacSyntheticDocumentArchiveQuery;

namespace RAC.Application;

/// <summary>Consolidates only digests of selected fictional declarations as hypotheses.
/// A presentation window and a canonical archive digest do not authenticate a source,
/// prove observation time or promote knowledge. No memory persistence or permissions.</summary>
public static class RacSyntheticArchiveMemoryConsolidation
{
    private static readonly RacBrainScope Scope=new("DEPARTMENT","demo-document-archive");

    public static RacCognitiveMemorySnapshot Consolidate(Archive.Snapshot snapshot,Query.Filter filter,
        DateTimeOffset observedUtc,DateTimeOffset expiresUtc,DateTimeOffset asOf)
    {
        if(observedUtc==default||expiresUtc<=observedUtc||expiresUtc-observedUtc>TimeSpan.FromDays(366)||
            asOf<observedUtc||asOf>=expiresUtc)
            throw new ArgumentException("Invalid fictional presentation validity window.");
        var selection=Query.Search(snapshot,filter);
        // Use entire selected groups, including competing values from other declared sources.
        // Every declaration remains hypothetical, even when marked validated in the input.
        // Repeated declarations refer to one archive digest, not independent source proofs.
        var envelopes=new List<RacCognitiveMemoryEnvelope>();
        foreach(var group in selection.Groups)
        {
            var subject=Hash("RAC_ARCHIVE_MEMORY_SUBJECT_V1:"+group.Topic);
            var predicate=Hash("RAC_ARCHIVE_MEMORY_VERSION_V1:"+group.Version.ToString(CultureInfo.InvariantCulture));
            foreach(var value in group.Values)
            {
                var valueDigest=Hash("RAC_ARCHIVE_MEMORY_VALUE_V1:"+value.Value);
                foreach(var entry in value.Evidence)
                {
                    var digest=Convert.FromHexString(Hash("RAC_ARCHIVE_MEMORY_ENTRY_V1:"+entry.Id));
                    var id=new Guid(digest.AsSpan(0,16));
                    envelopes.Add(RacCognitiveMemoryConsolidation.Seal(new(Scope,id,"SEMANTIC",subject,predicate,valueDigest,
                        "HYPOTHESIS",selection.SnapshotEvidenceSha256,observedUtc,expiresUtc)));
                }
            }
        }
        return RacCognitiveMemoryConsolidation.Consolidate(Scope,envelopes,asOf);
    }

    /// <summary>Exports the existing hypothetical projection, not independent evidence.</summary>
    public static void ExportJson(Stream destination,Archive.Snapshot snapshot,Query.Filter filter,
        DateTimeOffset observedUtc,DateTimeOffset expiresUtc,DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||!destination.CanSeek||destination.Length!=0||destination.Position!=0)
            throw new ArgumentException("A new empty destination is required.",nameof(destination));
        var report=Consolidate(snapshot,filter,observedUtc,expiresUtc,asOf);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_ARCHIVE_MEMORY_EXPORT_V1",Scope="SYNTHETIC_ONLY",
            ArchiveEvidenceSha256=snapshot.Review.EvidenceSha256,Selection=filter,
            PresentationObservedUtc=observedUtc.ToUniversalTime(),
            PresentationExpiresUtc=expiresUtc.ToUniversalTime(),AsOf=asOf.ToUniversalTime(),Report=report
        });
        if(bytes.Length>4*1024*1024)throw new InvalidDataException("Fictional memory export exceeds limit.");
        destination.Write(bytes);
    }

    private static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
