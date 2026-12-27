using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

// An advisory index of already-authorized metadata. Not an ACL, not origin
// authentication, not an execution engine. Never send private raw content.
public sealed record RacBrainScope(string Kind,string Id);
public sealed record RacBrainNodeClaim(string Id,string Type);
public sealed record RacBrainRelationClaim(string FromId,string ToId,string Type,string Basis);
public sealed record RacBrainBundle(RacBrainScope Scope,string SourceId,string OriginType,string OriginReference,
    string OriginSha256,DateTimeOffset ObservedUtc,DateTimeOffset ExpiresUtc,
    IReadOnlyList<RacBrainNodeClaim> Nodes,IReadOnlyList<RacBrainRelationClaim> Relations);
public sealed record RacBrainEnvelope(RacBrainBundle Bundle,string BundleSha256);
public sealed record RacBrainProvenance(string SourceId,string OriginType,string OriginReference,string OriginSha256,
    string BundleSha256,DateTimeOffset ObservedUtc,DateTimeOffset ExpiresUtc);
public sealed record RacBrainNode(string Id,string Type,IReadOnlyList<RacBrainProvenance> Provenance);
public sealed record RacBrainRelation(string FromId,string ToId,string Type,string Basis,RacBrainProvenance Provenance);
public sealed record RacBrainSnapshot(RacBrainScope Scope,string Status,IReadOnlyList<string> Reasons,
    IReadOnlyList<RacBrainNode> Nodes,IReadOnlyList<RacBrainRelation> Relations,string SnapshotSha256)
{
    public bool AuthorizationVerified=>false;
    public bool OriginContentVerified=>false;
    public bool ExecutionAuthorized=>false;
    public bool TradingAuthorized=>false;
}

public static class RacBrainKnowledgeGraph
{
    private const int MaxBundles=10000;
    private const int MaxClaimsPerBundle=1000;
    private const int MaxScopedClaims=100000;

    public static RacBrainEnvelope Seal(RacBrainBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        if(!ValidScope(bundle.Scope)||!ValidId(bundle.SourceId)||!ValidId(bundle.OriginReference)||
            bundle.OriginType is not ("COMMIT" or "MEMORY" or "EVENT" or "RESEARCH" or "REGISTRY")||
            !ValidDigest(bundle.OriginSha256)||bundle.ObservedUtc==default||
            bundle.ExpiresUtc<=bundle.ObservedUtc||bundle.ExpiresUtc-bundle.ObservedUtc>TimeSpan.FromDays(366)||
            bundle.Nodes is null||bundle.Relations is null||bundle.Nodes.Count>MaxClaimsPerBundle||
            bundle.Relations.Count>MaxClaimsPerBundle||
            bundle.Nodes.Any(x=>x is null||!ValidId(x.Id)||!ValidNodeType(x.Type))||
            bundle.Relations.Any(x=>x is null||!ValidId(x.FromId)||!ValidId(x.ToId)||x.FromId==x.ToId||
                !ValidRelationType(x.Type)||x.Basis is not ("DECLARED_FACT" or "INFERENCE")))
            throw new ArgumentException("Invalid graph metadata bundle.",nameof(bundle));

        var canonical=bundle with {
            ObservedUtc=bundle.ObservedUtc.ToUniversalTime(),ExpiresUtc=bundle.ExpiresUtc.ToUniversalTime(),
            Nodes=Array.AsReadOnly(bundle.Nodes.Distinct().OrderBy(x=>x.Id,StringComparer.Ordinal)
                .ThenBy(x=>x.Type,StringComparer.Ordinal).ToArray()),
            Relations=Array.AsReadOnly(bundle.Relations.Distinct().OrderBy(x=>x.FromId,StringComparer.Ordinal)
                .ThenBy(x=>x.ToId,StringComparer.Ordinal).ThenBy(x=>x.Type,StringComparer.Ordinal)
                .ThenBy(x=>x.Basis,StringComparer.Ordinal).ToArray())
        };
        return new(canonical,Hash(new{Schema="RAC_BRAIN_BUNDLE_V1",Bundle=canonical}));
    }

    // Scope labels describe a partition, not proof of a user's authorization.
    // Callers must filter/authorize before invoking this internal-use projection.
    public static RacBrainSnapshot Project(RacBrainScope scope,IReadOnlyList<RacBrainEnvelope> envelopes,DateTimeOffset asOf)
    {
        if(!ValidScope(scope))throw new ArgumentException("Invalid graph scope.",nameof(scope));
        ArgumentNullException.ThrowIfNull(envelopes);
        if(envelopes.Count>MaxBundles)throw new ArgumentException("Graph input capacity exceeded.",nameof(envelopes));
        asOf=asOf.ToUniversalTime();
        var reasons=new SortedSet<string>(StringComparer.Ordinal);
        var candidates=new List<RacBrainEnvelope>();
        int scopedClaims=0;

        foreach(var envelope in envelopes)
        {
            // Filter before any validation, digest, count or reporting of claims.
            // In particular, an invalid unrelated envelope cannot affect output.
            if(envelope?.Bundle?.Scope!=scope)continue;
            RacBrainEnvelope canonical;
            try{canonical=Seal(envelope.Bundle);}
            catch(ArgumentException){reasons.Add("INVALID_BUNDLE");continue;}
            scopedClaims+=canonical.Bundle.Nodes.Count+canonical.Bundle.Relations.Count;
            if(scopedClaims>MaxScopedClaims)throw new ArgumentException("Scoped graph capacity exceeded.",nameof(envelopes));
            if(canonical.BundleSha256!=envelope.BundleSha256)
            {reasons.Add("BUNDLE_DIGEST_MISMATCH");continue;}
            if(canonical.Bundle.ObservedUtc>asOf||canonical.Bundle.ExpiresUtc<=asOf)
            {reasons.Add("OUTSIDE_VALIDITY_WINDOW");continue;}
            candidates.Add(canonical);
        }

        var valid=new List<RacBrainEnvelope>();
        foreach(var group in candidates.GroupBy(x=>x.Bundle.SourceId,StringComparer.Ordinal).OrderBy(x=>x.Key,StringComparer.Ordinal))
        {
            if(group.Select(x=>x.BundleSha256).Distinct(StringComparer.Ordinal).Count()!=1)
            {reasons.Add("CONFLICTING_SOURCE_ID");continue;}
            valid.Add(group.First());
        }

        var nodes=new List<RacBrainNode>();
        foreach(var group in valid.SelectMany(x=>x.Bundle.Nodes.Select(n=>(Node:n,Source:Origin(x))))
            .GroupBy(x=>x.Node.Id,StringComparer.Ordinal).OrderBy(x=>x.Key,StringComparer.Ordinal))
        {
            var types=group.Select(x=>x.Node.Type).Distinct(StringComparer.Ordinal).ToArray();
            if(types.Length!=1){reasons.Add("CONFLICTING_NODE_TYPE");continue;}
            nodes.Add(new(group.Key,types[0],Array.AsReadOnly(group.Select(x=>x.Source).Distinct()
                .OrderBy(x=>x.SourceId,StringComparer.Ordinal).ToArray())));
        }
        var byId=nodes.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var relations=new List<RacBrainRelation>();
        foreach(var envelope in valid)
        foreach(var edge in envelope.Bundle.Relations)
        {
            if(!byId.TryGetValue(edge.FromId,out var from)||!byId.TryGetValue(edge.ToId,out var to))
            {reasons.Add("MISSING_SCOPED_ENDPOINT");continue;}
            if(!Compatible(edge.Type,from.Type,to.Type))
            {reasons.Add("RELATION_TYPE_MISMATCH");continue;}
            relations.Add(new(edge.FromId,edge.ToId,edge.Type,edge.Basis,Origin(envelope)));
        }

        var canonicalRelations=relations.OrderBy(x=>x.FromId,StringComparer.Ordinal).ThenBy(x=>x.ToId,StringComparer.Ordinal)
            .ThenBy(x=>x.Type,StringComparer.Ordinal).ThenBy(x=>x.Basis,StringComparer.Ordinal)
            .ThenBy(x=>x.Provenance.SourceId,StringComparer.Ordinal).ToArray();
        var status=reasons.Count>0?"PARTIAL_QUARANTINED":nodes.Count==0?"NO_SCOPED_EVIDENCE":"SCOPED_METADATA_ONLY";
        var digest=Hash(new {Schema="RAC_BRAIN_SNAPSHOT_V1",Scope=scope,AsOfUtc=asOf,Status=status,
            Reasons=reasons.ToArray(),Nodes=nodes,Relations=canonicalRelations});
        return new(scope,status,Array.AsReadOnly(reasons.ToArray()),nodes.AsReadOnly(),
            Array.AsReadOnly(canonicalRelations),digest);
    }

    private static RacBrainProvenance Origin(RacBrainEnvelope e)=>new(e.Bundle.SourceId,e.Bundle.OriginType,e.Bundle.OriginReference,
        e.Bundle.OriginSha256,e.BundleSha256,e.Bundle.ObservedUtc,e.Bundle.ExpiresUtc);
    private static bool ValidScope(RacBrainScope? scope)=>scope is not null&&scope.Kind is "AGENT" or "DEPARTMENT"&&ValidId(scope.Id);
    private static bool ValidNodeType(string? type)=>type is "COMPONENT" or "AGENT" or "DEPARTMENT" or "DECISION" or "STRATEGY" or "EVENT" or "EVIDENCE" or "EXPERIMENT";
    private static bool ValidRelationType(string? type)=>type is "DEPENDS_ON" or "MEMBER_OF" or "REFERENCES" or "EVALUATED_BY" or "PRODUCED" or "RECORDED_BY";
    private static bool Compatible(string relation,string from,string to)=>(relation,from,to) switch {
        ("DEPENDS_ON","COMPONENT","COMPONENT")=>true,
        ("MEMBER_OF","AGENT","DEPARTMENT")=>true,
        ("REFERENCES","DECISION","EVIDENCE")=>true,
        ("REFERENCES","EVENT","EVIDENCE")=>true,
        ("EVALUATED_BY","STRATEGY","EXPERIMENT")=>true,
        ("PRODUCED","EXPERIMENT","EVIDENCE")=>true,
        ("RECORDED_BY","EVENT","AGENT")=>true,
        _=>false
    };
    private static bool ValidId(string? value)=>value is {Length:>0 and <=100}&&char.IsAsciiLetterOrDigit(value[0])&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static bool ValidDigest(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
