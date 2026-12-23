using System.Security.Cryptography;
using System.Text.Json;
using RAC.Application;

namespace RAC.Infrastructure;

/// <summary>Pure, bounded retrieval of declared references from already-authorized
/// metadata. A scope label is not an authorization grant. Never accepts document text,
/// authenticates a license, generates embeddings, persists a vector, or invokes an LLM.
/// The result is a declared review context, not verified source custody or independent review.</summary>
public static class RacScopedKnowledgeReview
{
    private const int MaxDocuments=1000;
    private const int MaxMetadata=10000;
    private const int MaxDimensions=4096;
    private const int MaxReferences=20;
    private const double MinimumNormSquared=1e-12;

    public sealed record Document(RacBrainScope Scope,string SourceId,Guid MemoryId,string OriginSha256,
        string ModelSha256,string LicenseUrl,bool AbstractScopeDeclared,DateTimeOffset ObservedUtc,
        DateTimeOffset ExpiresUtc,IReadOnlyList<double> Vector);
    public sealed record Envelope(Document Document,string DocumentSha256);
    public sealed record Council(RacBrainScope Scope,string SourceId,Guid MemoryId,string OriginSha256,
        IReadOnlyList<RacCollectiveMemoryReview.Review> CollectiveReviews,
        IReadOnlyList<RacScientificReviewConsensus.Review> ScientificReviews);
    public sealed record RankedSource(RacPromptClaimReview.Source Reference,int SimilarityPpm);
    public sealed record Result(string Status,IReadOnlyList<string> Reasons,IReadOnlyList<RankedSource> Sources,
        string? ContextSha256)
    {
        public bool OriginVerified=>false;
        public bool AuthorizationVerified=>false;
        public bool LicenseVerified=>false;
        public bool EmbeddingModelVerified=>false;
        public bool IndependentReviewVerified=>false;
        public bool SharingAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool TradingAuthorized=>false;
        public bool PromptActivationAuthorized=>false;
        public int ExternalTokens=>0;
    }

    public static Envelope Seal(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if(!ValidScope(document.Scope)||!Id(document.SourceId)||document.MemoryId==Guid.Empty||
            !Digest(document.OriginSha256)||!Digest(document.ModelSha256)||
            document.LicenseUrl is not {Length:>0 and <=256}||
            document.LicenseUrl.Any(c=>c<' '||c>'~')||
            document.ObservedUtc==default||document.ExpiresUtc<=document.ObservedUtc||
            document.ExpiresUtc-document.ObservedUtc>TimeSpan.FromDays(366))
            throw new ArgumentException("Invalid declared retrieval document.");
        var canonical=document with
        {
            ObservedUtc=document.ObservedUtc.ToUniversalTime(),
            ExpiresUtc=document.ExpiresUtc.ToUniversalTime(),
            Vector=Array.AsReadOnly(ValidateVector(document.Vector))
        };
        return new(canonical,Hash(new{Schema="RAC_DECLARED_KNOWLEDGE_DOCUMENT_V1",Document=canonical}));
    }

    public static Result Evaluate(RacBrainScope scope,IReadOnlyList<Envelope> documents,
        IReadOnlyList<RacBrainEnvelope> graph,IReadOnlyList<RacCognitiveMemoryEnvelope> memory,
        IReadOnlyList<Council> councils,string modelSha256,IReadOnlyList<double> queryVector,
        DateTimeOffset asOf,int limit)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(councils);
        if(!ValidScope(scope)||!Digest(modelSha256)||asOf==default||limit is <1 or >MaxReferences||
            documents.Count>MaxDocuments||graph.Count>MaxMetadata||memory.Count>MaxMetadata||
            councils.Count>MaxDocuments)
            throw new ArgumentException("Invalid bounded retrieval request.");
        asOf=asOf.ToUniversalTime();
        var query=ValidateVector(queryVector);
        Result Block(string reason)=>new("ABSTAIN",Array.AsReadOnly(new[]{reason}),[],null);
        var normalized=new List<Envelope>();
        // Scope first: unrelated invalid content must not change diagnostics, selection or digest.
        foreach(var envelope in documents)
        {
            if(envelope?.Document?.Scope!=scope)continue;
            Envelope sealedDocument;
            try{sealedDocument=Seal(envelope.Document);}
            catch(ArgumentException){return Block("INVALID_DOCUMENT_METADATA");}
            if(envelope.DocumentSha256!=sealedDocument.DocumentSha256)
                return Block("DOCUMENT_DIGEST_MISMATCH");
            var doc=sealedDocument.Document;
            if(doc.ObservedUtc>asOf||doc.ExpiresUtc<=asOf)
                return Block("DOCUMENT_OUTSIDE_VALIDITY_WINDOW");
            if(doc.ModelSha256!=modelSha256||doc.Vector.Count!=query.Length)
                return Block("EMBEDDING_SPACE_MISMATCH");
            if(!ResearchAbstractUsagePolicy.Evaluate(doc.LicenseUrl,doc.AbstractScopeDeclared).PersistentStorageAllowed)
                return Block("LICENSE_SCOPE_REVIEW_REQUIRED");
            normalized.Add(sealedDocument);
        }
        var distinct=new List<Envelope>();
        foreach(var group in normalized.GroupBy(x=>x.Document.SourceId,StringComparer.Ordinal)
            .OrderBy(x=>x.Key,StringComparer.Ordinal))
        {
            if(group.Select(x=>x.DocumentSha256).Distinct(StringComparer.Ordinal).Count()!=1)
                return Block("CONFLICTING_DOCUMENT_ID");
            distinct.Add(group.First());
        }
        if(distinct.Count==0)return Block("NO_RELEVANT_REFERENCES");
        // Do not inflate ranked context by presenting one origin or memory identity as multiple documents.
        if(distinct.Select(x=>x.Document.MemoryId).Distinct().Count()!=distinct.Count||
            distinct.Select(x=>x.Document.OriginSha256).Distinct(StringComparer.Ordinal).Count()!=distinct.Count)
            return Block("CONFLICTING_DOCUMENT_ID");

        var graphRows=graph.Where(x=>x?.Bundle?.Scope==scope).ToArray();
        var memoryRows=memory.Where(x=>x?.Statement?.Scope==scope).ToArray();
        var graphSnapshot=RacBrainKnowledgeGraph.Project(scope,graphRows,asOf);
        if(graphSnapshot.Status!="SCOPED_METADATA_ONLY")return Block("GRAPH_NOT_COMPLETE");
        var memorySnapshot=RacCognitiveMemoryConsolidation.Consolidate(scope,memoryRows,asOf);
        if(memorySnapshot.Status!="CONSOLIDATED_METADATA_ONLY")return Block("MEMORY_NOT_COMPLETE");
        var scopedCouncils=councils.Where(x=>x?.Scope==scope).ToArray();
        if(scopedCouncils.Length!=distinct.Count||
            scopedCouncils.Select(x=>x.SourceId).Distinct(StringComparer.Ordinal).Count()!=distinct.Count||
            scopedCouncils.Any(x=>!Id(x.SourceId)))
            return Block("COUNCIL_INCOMPLETE_OR_INVALID");
        var bySource=scopedCouncils.ToDictionary(x=>x.SourceId,StringComparer.Ordinal);
        var ranked=new List<(RankedSource Source,string DocumentSha256,string CouncilSha256)>();
        foreach(var envelope in distinct)
        {
            var doc=envelope.Document;
            // A graph source with the right label but wrong origin, time, or node type cannot be used.
            if(!graphSnapshot.Nodes.Any(n=>n.Id==doc.SourceId&&n.Type=="EVIDENCE"&&
                n.Provenance.Any(p=>p.SourceId==doc.SourceId&&p.OriginType=="RESEARCH"&&
                    p.OriginSha256==doc.OriginSha256&&p.ObservedUtc==doc.ObservedUtc&&p.ExpiresUtc==doc.ExpiresUtc)))
                return Block("SOURCE_PROVENANCE_MISMATCH");
            // The projector already verified seals and quarantined conflicting/stale entries.
            // Bind the exact memory identity, declared origin and claim, not merely a shared digest.
            var statement=memoryRows.Select(x=>x.Statement).FirstOrDefault(s=>s.Id==doc.MemoryId&&
                s.OriginSha256==doc.OriginSha256&&s.ObservedUtc==doc.ObservedUtc&&s.ExpiresUtc==doc.ExpiresUtc&&
                s.Basis=="EVIDENCE"&&(s.Kind is "FINANCIAL" or "SCIENTIFIC"));
            if(statement is null||!memorySnapshot.Claims.Any(c=>c.Kind==statement.Kind&&
                c.SubjectSha256==statement.SubjectSha256&&c.PredicateSha256==statement.PredicateSha256&&
                c.ValueSha256==statement.ValueSha256&&c.EvidenceDigests.Contains(doc.OriginSha256,StringComparer.Ordinal)))
                return Block("SOURCE_PROVENANCE_MISMATCH");

            if(!bySource.TryGetValue(doc.SourceId,out var council)||council.MemoryId!=doc.MemoryId||
                council.OriginSha256!=doc.OriginSha256||council.CollectiveReviews is null||
                council.ScientificReviews is null||council.CollectiveReviews.Count>3||
                council.ScientificReviews.Count>3)
                return Block("COUNCIL_INCOMPLETE_OR_INVALID");
            var collective=council.CollectiveReviews.ToArray();
            var scientific=council.ScientificReviews.ToArray();
            if(collective.Length>3||scientific.Length>3||
                collective.Any(r=>r is null||!Id(r.EvidenceId))||
                scientific.Any(r=>r is null||r.ReviewerId is not ("ana" or "rebeca" or "carlos")))
                return Block("COUNCIL_INCOMPLETE_OR_INVALID");
            var reviewed=RacCollectiveMemoryReview.Evaluate(doc.MemoryId,collective);
            if(reviewed.State=="REJECTED")return Block("COUNCIL_REJECTED");
            if(reviewed.State!="REVIEW_COMPLETE"||
                RacScientificReviewConsensus.Inspect(doc.OriginSha256,scientific).State!="DOCUMENTED_CONSENSUS_UNVERIFIED")
                return Block("COUNCIL_INCOMPLETE_OR_INVALID");
            var councilHash=Hash(new
            {
                Schema="RAC_DECLARED_KNOWLEDGE_COUNCIL_V1",doc.Scope,doc.SourceId,doc.MemoryId,doc.OriginSha256,
                Collective=collective.OrderBy(x=>x.ReviewerId,StringComparer.Ordinal).ToArray(),
                Scientific=scientific.OrderBy(x=>x.ReviewerId,StringComparer.Ordinal).ToArray()
            });
            var score=SimilarityPpm(query,doc.Vector);
            if(score>0)ranked.Add((new(new(doc.SourceId,doc.OriginSha256,doc.ObservedUtc),score),
                envelope.DocumentSha256,councilHash));
        }
        var selected=ranked.OrderByDescending(x=>x.Source.SimilarityPpm)
            .ThenBy(x=>x.Source.Reference.SourceId,StringComparer.Ordinal).Take(limit).ToArray();
        if(selected.Length==0)return Block("NO_RELEVANT_REFERENCES");
        var contextHash=Hash(new
        {
            Schema="RAC_DECLARED_KNOWLEDGE_CONTEXT_V1",Scope=scope,AsOfUtc=asOf,ModelSha256=modelSha256,
            QuerySha256=Hash(query),Limit=limit,
            GraphSha256=graphSnapshot.SnapshotSha256,MemorySha256=memorySnapshot.SnapshotSha256,
            Selected=selected.Select(x=>new{x.Source,x.DocumentSha256,x.CouncilSha256}).ToArray()
        });
        return new("DECLARED_REVIEW_CONTEXT",[],Array.AsReadOnly(selected.Select(x=>x.Source).ToArray()),contextHash);
    }

    private static double[] ValidateVector(IReadOnlyList<double> vector)
    {
        if(vector is null||vector.Count is <4 or >MaxDimensions)
            throw new ArgumentException("Invalid declared embedding dimensions.");
        var copy=vector.ToArray();
        if(copy.Length is <4 or >MaxDimensions||
            copy.Any(x=>!double.IsFinite(x)||x< -1d||x>1d)||copy.Sum(x=>x*x)<MinimumNormSquared)
            throw new ArgumentException("Invalid declared embedding values.");
        for(var i=0;i<copy.Length;i++)if(copy[i]==0d)copy[i]=0d;
        return copy;
    }

    private static int SimilarityPpm(double[] query,IReadOnlyList<double> vector)
    {
        double dot=0,left=0,right=0;
        for(var i=0;i<query.Length;i++)
        {
            dot+=query[i]*vector[i];
            left+=query[i]*query[i];
            right+=vector[i]*vector[i];
        }
        var similarity=Math.Clamp(dot/Math.Sqrt(left*right),-1d,1d);
        return checked((int)Math.Round(similarity*1000000d,MidpointRounding.AwayFromZero));
    }
    private static bool ValidScope(RacBrainScope? scope)=>scope is not null&&
        (scope.Kind is "AGENT" or "DEPARTMENT")&&Id(scope.Id);
    private static bool Id(string? value)=>value is {Length:>0 and <=96}&&
        value[0] is >= 'a' and <= 'z'&&value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static bool Digest(string? value)=>value is {Length:64}&&
        value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
