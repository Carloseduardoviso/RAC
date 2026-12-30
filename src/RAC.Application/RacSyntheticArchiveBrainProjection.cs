using System.Security.Cryptography;
using System.Text.Json;
using Archive = RAC.Application.RacSyntheticDocumentRevisionArchive;
using Query = RAC.Application.RacSyntheticDocumentArchiveQuery;

namespace RAC.Application;

/// <summary>
/// Consults a fictional archive snapshot as a Brain metadata graph.
/// The caller supplies a presentation validity window, not evidence of historical observation.
/// No private content, source authentication, knowledge promotion, authority or execution.
/// </summary>
public static class RacSyntheticArchiveBrainProjection
{
    private static readonly RacBrainScope Scope = new("DEPARTMENT","demo-document-archive");

    public sealed record GroupNode(string Topic,int Version,string NodeId);
    public sealed record Report(Query.Result Query,IReadOnlyList<GroupNode> GroupNodes,RacBrainSnapshot Graph);

    public static Report Project(Archive.Snapshot snapshot,Query.Filter filter,
        DateTimeOffset observedUtc,DateTimeOffset expiresUtc,DateTimeOffset asOf)
    {
        if(observedUtc==default||expiresUtc<=observedUtc||expiresUtc-observedUtc>TimeSpan.FromDays(366)||
            asOf<observedUtc||asOf>=expiresUtc)
            throw new ArgumentException("Invalid fictional presentation validity window.");
        var selection=Query.Search(snapshot,filter);
        var groups=new List<GroupNode>(selection.Groups.Count);
        var bundles=new List<RacBrainEnvelope>();
        foreach(var group in selection.Groups)
        {
            string groupId="demo-group-"+Convert.ToHexString(SHA256.HashData(
                JsonSerializer.SerializeToUtf8Bytes(new {group.Topic,group.Version}))).ToLowerInvariant();
            groups.Add(new(group.Topic,group.Version,groupId));
            foreach(var value in group.Values)
            foreach(var entry in value.Evidence)
            {
                string evidenceId="demo-entry-"+entry.Id;
                // Each declaration uses a distinct bundle even when source or value repeats.
                // Origin digest is the canonical archive identity, not an independent source-byte proof.
                bundles.Add(RacBrainKnowledgeGraph.Seal(new RacBrainBundle(Scope,entry.Id,"MEMORY",entry.SourceId,
                    selection.SnapshotEvidenceSha256,observedUtc,expiresUtc,
                    [new(groupId,"EVENT"),new(evidenceId,"EVIDENCE")],
                    [new(groupId,evidenceId,"REFERENCES","DECLARED_FACT")])));
            }
        }
        var graph=RacBrainKnowledgeGraph.Project(Scope,bundles,asOf);
        return new(selection,groups.AsReadOnly(),graph);
    }
    /// <summary>Writes a portable fictional projection, not an independently verified source.</summary>
    public static void ExportJson(Stream destination,Archive.Snapshot snapshot,Query.Filter filter,
        DateTimeOffset observedUtc,DateTimeOffset expiresUtc,DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||!destination.CanSeek||destination.Position!=0||destination.Length!=0)
            throw new ArgumentException("Use a new empty seekable stream.",nameof(destination));
        var report=Project(snapshot,filter,observedUtc,expiresUtc,asOf);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_ARCHIVE_BRAIN_EXPORT_V1",Scope="SYNTHETIC_ONLY",
            PresentationObservedUtc=observedUtc.ToUniversalTime(),PresentationExpiresUtc=expiresUtc.ToUniversalTime(),
            AsOf=asOf.ToUniversalTime(),Report=report
        });
        if(bytes.Length>16*1024*1024)throw new InvalidDataException("Fictional projection exceeds export limit.");
        destination.Write(bytes);
    }
}