using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

// Advisory metadata only. EVIDENCE is a declared basis, not authenticated proof.
// The caller must authorize source access; never pass private raw memory.
public sealed record RacCognitiveMemoryStatement(RacBrainScope Scope,Guid Id,string Kind,
    string SubjectSha256,string PredicateSha256,string ValueSha256,string Basis,string OriginSha256,
    DateTimeOffset ObservedUtc,DateTimeOffset ExpiresUtc);
public sealed record RacCognitiveMemoryEnvelope(RacCognitiveMemoryStatement Statement,string EnvelopeSha256);
public sealed record RacCognitiveMemoryClaim(string Kind,string SubjectSha256,string PredicateSha256,string ValueSha256,
    IReadOnlyList<string> EvidenceDigests,IReadOnlyList<string> HypothesisDigests)
{
    // Distinct declared origin hashes, never a count of independent verified sources.
    public int DistinctOriginCount=>EvidenceDigests.Union(HypothesisDigests,StringComparer.Ordinal).Count();
}
public sealed record RacCognitiveMemorySnapshot(RacBrainScope Scope,DateTimeOffset AsOfUtc,string Status,
    IReadOnlyList<string> Reasons,IReadOnlyList<RacCognitiveMemoryClaim> Claims,string SnapshotSha256)
{
    public bool OriginVerified=>false;
    public bool AuthorizationVerified=>false;
    public bool PromotionAuthorized=>false;
    public bool ExecutionAuthorized=>false;
    public bool TradingAuthorized=>false;
}

public static class RacCognitiveMemoryConsolidation
{
    private const int MaxEntries=10000;

    public static RacCognitiveMemoryEnvelope Seal(RacCognitiveMemoryStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if(!ValidScope(statement.Scope)||statement.Id==Guid.Empty||
            statement.Kind is not ("EPISODIC" or "SEMANTIC" or "PROCEDURAL" or "FINANCIAL" or "CORRECTIVE" or "SCIENTIFIC")||
            statement.Basis is not ("EVIDENCE" or "HYPOTHESIS")||
            !ValidDigest(statement.SubjectSha256)||!ValidDigest(statement.PredicateSha256)||
            !ValidDigest(statement.ValueSha256)||!ValidDigest(statement.OriginSha256)||
            statement.ObservedUtc==default||statement.ExpiresUtc<=statement.ObservedUtc||
            statement.ExpiresUtc-statement.ObservedUtc>TimeSpan.FromDays(366))
            throw new ArgumentException("Invalid cognitive memory metadata.",nameof(statement));
        var canonical=statement with {
            ObservedUtc=statement.ObservedUtc.ToUniversalTime(),ExpiresUtc=statement.ExpiresUtc.ToUniversalTime()
        };
        return new(canonical,Hash(new {Schema="RAC_COGNITIVE_STATEMENT_V1",Statement=canonical}));
    }

    public static RacCognitiveMemorySnapshot Consolidate(RacBrainScope scope,
        IReadOnlyList<RacCognitiveMemoryEnvelope> envelopes,DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(envelopes);
        if(!ValidScope(scope)||asOf==default)
            throw new ArgumentException("Invalid cognitive memory projection.");

        // Require one bounded, count-consistent snapshot before inspecting metadata.
        // Structural input failures expose no scope, digest, or foreign diagnostics.
        var snapshot=Snapshot(envelopes);
        asOf=asOf.ToUniversalTime();
        var reasons=new SortedSet<string>(StringComparer.Ordinal);
        var candidates=new List<RacCognitiveMemoryEnvelope>();
        foreach(var envelope in snapshot)
        {

            // Never reveal foreign scope validation outcomes.
            if(envelope?.Statement?.Scope!=scope)continue;
            RacCognitiveMemoryEnvelope canonical;
            try{canonical=Seal(envelope.Statement);}
            catch(ArgumentException){reasons.Add("INVALID_METADATA");continue;}
            if(envelope.EnvelopeSha256!=canonical.EnvelopeSha256)
            {reasons.Add("DIGEST_MISMATCH");continue;}
            candidates.Add(canonical);
        }

        var current=new List<RacCognitiveMemoryStatement>();
        foreach(var identity in candidates.GroupBy(x=>x.Statement.Id))
        {
            // An immutable declaration cannot have conflicting payloads, even if one is stale.
            if(identity.Select(x=>x.EnvelopeSha256).Distinct(StringComparer.Ordinal).Count()!=1)
            {reasons.Add("CONFLICTING_SOURCE_ID");continue;}
            var statement=identity.First().Statement;
            if(statement.ObservedUtc>asOf||statement.ExpiresUtc<=asOf)
            {reasons.Add("OUTSIDE_VALIDITY_WINDOW");continue;}
            current.Add(statement);
        }

        var claims=new List<RacCognitiveMemoryClaim>();
        foreach(var group in current.GroupBy(x=>(x.Kind,x.SubjectSha256,x.PredicateSha256))
            .OrderBy(g=>g.Key.Kind,StringComparer.Ordinal)
            .ThenBy(g=>g.Key.SubjectSha256,StringComparer.Ordinal)
            .ThenBy(g=>g.Key.PredicateSha256,StringComparer.Ordinal))
        {
            var values=group.Select(x=>x.ValueSha256).Distinct(StringComparer.Ordinal).ToArray();
            // No majority voting; competing declared values require independent review.
            if(values.Length!=1){reasons.Add("CONTRADICTORY_CLAIM");continue;}
            claims.Add(new(group.Key.Kind,group.Key.SubjectSha256,group.Key.PredicateSha256,values[0],
                OriginDigests(group,"EVIDENCE"),OriginDigests(group,"HYPOTHESIS")));
        }

        string status=reasons.Count>0?"PARTIAL_QUARANTINED":claims.Count==0?"NO_CURRENT_METADATA":"CONSOLIDATED_METADATA_ONLY";
        var digest=Hash(new {Schema="RAC_COGNITIVE_SNAPSHOT_V1",Scope=scope,AsOfUtc=asOf,Status=status,
            Reasons=reasons.ToArray(),Claims=claims});
        return new(scope,asOf,status,Array.AsReadOnly(reasons.ToArray()),claims.AsReadOnly(),digest);
    }

    private static List<RacCognitiveMemoryEnvelope> Snapshot(IReadOnlyList<RacCognitiveMemoryEnvelope> envelopes)
    {
        try
        {
            int declared=envelopes.Count;
            if(declared is <0 or >MaxEntries)
                throw new ArgumentException("Invalid cognitive memory projection.");
            var rows=new List<RacCognitiveMemoryEnvelope>(declared);
            foreach(var envelope in envelopes)
            {
                if(rows.Count==declared)
                    throw new ArgumentException("Invalid cognitive memory projection.");
                rows.Add(envelope);
            }
            if(rows.Count!=declared||envelopes.Count!=declared)
                throw new ArgumentException("Invalid cognitive memory projection.");
            return rows;
        }
        catch(InvalidOperationException)
        {
            // A collection that changes during enumeration has no trustworthy snapshot.
            throw new ArgumentException("Invalid cognitive memory projection.");
        }
    }

    private static IReadOnlyList<string> OriginDigests(IEnumerable<RacCognitiveMemoryStatement> statements,string basis)
        =>Array.AsReadOnly(statements.Where(x=>x.Basis==basis).Select(x=>x.OriginSha256)
            .Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray());

    private static bool ValidScope(RacBrainScope? scope)=>scope is not null&&scope.Kind is "AGENT" or "DEPARTMENT"&&
        scope.Id is {Length:>0 and <=100}&&char.IsAsciiLetterOrDigit(scope.Id[0])&&
        scope.Id.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static bool ValidDigest(string? value)=>value is {Length:64}&&
        value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
