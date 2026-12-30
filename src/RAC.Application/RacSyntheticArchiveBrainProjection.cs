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
}