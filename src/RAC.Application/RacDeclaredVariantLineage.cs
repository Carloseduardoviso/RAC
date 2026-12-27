using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Local, declared genealogy of opaque variant references. Validates integrity,
/// coverage and chronology, not actual derivation, identity, independent evidence,
/// scientific validity or authorization. Does not generate or execute variants.
/// </summary>
public static class RacDeclaredVariantLineage
{
    private const int MaxVariants=1000;
    private const int MaxParents=2;

    public sealed record Manifest(string StudyId,DateTimeOffset DeclaredUtc,DateTimeOffset FreezeUtc,
        IReadOnlyList<string> VariantIds);
    public sealed record ManifestReceipt(Manifest Manifest,string ManifestSha256);
    public sealed record Parent(string VariantId,string ArtifactSha256);
    public sealed record Variant(string VariantId,string ManifestSha256,int Generation,
        string ArtifactSha256,string OriginSha256,DateTimeOffset ObservedUtc,IReadOnlyList<Parent> Parents);
    public sealed record Assessment(string Status,IReadOnlyList<string> Reasons,IReadOnlyList<Variant> Lineage,
        int DistinctArtifactCount,string? EvidenceSha256)
    {
        public bool SourceVerified=>false;
        public bool IndependenceVerified=>false;
        public bool ScientificValidationEstablished=>false;
        public bool PromotionAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static ManifestReceipt Seal(Manifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if(!ValidId(manifest.StudyId)||manifest.DeclaredUtc==default||
            manifest.FreezeUtc<=manifest.DeclaredUtc||
            manifest.FreezeUtc-manifest.DeclaredUtc>TimeSpan.FromDays(365))
            throw new ArgumentException("Invalid declared lineage manifest.");
        var ids=Snapshot(manifest.VariantIds,MaxVariants);
        if(ids is null||ids.Length==0||ids.Any(x=>!ValidId(x))||
            ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length)
            throw new ArgumentException("Invalid declared lineage manifest.");
        var canonical=manifest with
        {
            DeclaredUtc=manifest.DeclaredUtc.ToUniversalTime(),
            FreezeUtc=manifest.FreezeUtc.ToUniversalTime(),
            VariantIds=Array.AsReadOnly(ids.OrderBy(x=>x,StringComparer.Ordinal).ToArray())
        };
        return new(canonical,Hash(new{Schema="RAC_DECLARED_VARIANT_MANIFEST_V1",Manifest=canonical}));
    }

    public static Assessment Inspect(ManifestReceipt? receipt,IReadOnlyList<Variant>? declarations)
    {
        static Assessment Block(string reason)=>new("DECLARED_LINEAGE_BLOCKED",[reason],[],0,null);
        ManifestReceipt sealedManifest;
        try
        {
            if(receipt is null)return Block("INVALID_MANIFEST");
            sealedManifest=Seal(receipt.Manifest);
            if(receipt.ManifestSha256!=sealedManifest.ManifestSha256)return Block("INVALID_MANIFEST");
        }
        catch(ArgumentException){return Block("INVALID_MANIFEST");}

        var input=Snapshot(declarations,MaxVariants);
        if(input is null)return Block("INVALID_DECLARATION_BOUNDARY");
        var m=sealedManifest.Manifest;
        var canonical=new List<Variant>(input.Length);
        foreach(var row in input)
        {
            if(row is null||!ValidId(row.VariantId)||row.ManifestSha256!=sealedManifest.ManifestSha256||
                row.Generation is <0 or >=MaxVariants||!ValidDigest(row.ArtifactSha256)||
                !ValidDigest(row.OriginSha256)||row.ObservedUtc<=m.DeclaredUtc||row.ObservedUtc>m.FreezeUtc)
                return Block("INVALID_DECLARATION_BOUNDARY");
            var parents=Snapshot(row.Parents,MaxParents);
            if(parents is null||parents.Any(p=>p is null||!ValidId(p.VariantId)||!ValidDigest(p.ArtifactSha256))||
                parents.Select(p=>p.VariantId).Distinct(StringComparer.Ordinal).Count()!=parents.Length)
                return Block("INVALID_PARENT_BINDING");
            if(row.Generation==0&&parents.Length!=0||row.Generation>0&&parents.Length==0)
                return Block("INVALID_LINEAGE_ORDER");
            canonical.Add(row with
            {
                ObservedUtc=row.ObservedUtc.ToUniversalTime(),
                Parents=Array.AsReadOnly(parents.OrderBy(p=>p.VariantId,StringComparer.Ordinal).ToArray())
            });
        }

        var roster=m.VariantIds.ToHashSet(StringComparer.Ordinal);
        if(!roster.SetEquals(canonical.Select(x=>x.VariantId)))
            return Block("INCOMPLETE_OR_UNREGISTERED_VARIANTS");
        var resolved=new Dictionary<string,Variant>(StringComparer.Ordinal);
        foreach(var group in canonical.GroupBy(x=>x.VariantId,StringComparer.Ordinal))
        {
            // Compare complete normalized declarations, not reference equality of parent arrays.
            if(group.Select(x=>Hash(x)).Distinct(StringComparer.Ordinal).Count()!=1)
                return Block("CONFLICTING_VARIANT_ID");
            resolved.Add(group.Key,group.First());
        }
        foreach(var row in resolved.Values)
        {
            foreach(var binding in row.Parents)
            {
                if(!resolved.TryGetValue(binding.VariantId,out var parent)||
                    parent.ArtifactSha256!=binding.ArtifactSha256)
                    return Block("INVALID_PARENT_BINDING");
                if(parent.Generation>=row.Generation||parent.ObservedUtc>=row.ObservedUtc)
                    return Block("INVALID_LINEAGE_ORDER");
            }
        }

        var lineage=resolved.Values.OrderBy(x=>x.Generation)
            .ThenBy(x=>x.VariantId,StringComparer.Ordinal).ToArray();
        // Alias declarations are not independent observations or independent sources.
        int distinctArtifacts=lineage.Select(x=>x.ArtifactSha256).Distinct(StringComparer.Ordinal).Count();
        var digest=Hash(new
        {
            Schema="RAC_DECLARED_VARIANT_LINEAGE_V1",ManifestSha256=sealedManifest.ManifestSha256,
            Lineage=lineage,DistinctArtifactCount=distinctArtifacts
        });
        return new("DECLARED_LINEAGE_ONLY",[],Array.AsReadOnly(lineage),distinctArtifacts,digest);
    }

    public static bool Verify(ManifestReceipt? manifest,IReadOnlyList<Variant>? declarations,Assessment? report)
    {
        var expected=Inspect(manifest,declarations);
        if(report is null||expected.Status!="DECLARED_LINEAGE_ONLY"||report.Status!=expected.Status||
            report.DistinctArtifactCount!=expected.DistinctArtifactCount||report.EvidenceSha256!=expected.EvidenceSha256)
            return false;
        var reasons=Snapshot(report.Reasons,1);
        var rows=Snapshot(report.Lineage,MaxVariants);
        if(reasons is null||rows is null||!reasons.SequenceEqual(expected.Reasons)||rows.Length!=expected.Lineage.Count)
            return false;
        for(int i=0;i<rows.Length;i++)
        {
            var row=rows[i];
            var target=expected.Lineage[i];
            if(row is null||row.VariantId!=target.VariantId||row.ManifestSha256!=target.ManifestSha256||
                row.Generation!=target.Generation||row.ArtifactSha256!=target.ArtifactSha256||
                row.OriginSha256!=target.OriginSha256||!row.ObservedUtc.EqualsExact(target.ObservedUtc))
                return false;
            var parents=Snapshot(row.Parents,MaxParents);
            if(parents is null||!parents.SequenceEqual(target.Parents))return false;
        }
        return !report.SourceVerified&&!report.IndependenceVerified&&!report.ScientificValidationEstablished&&
            !report.PromotionAuthorized&&!report.ExecutionAuthorized&&!report.TradingAuthorized;
    }

    private static T[]? Snapshot<T>(IReadOnlyList<T>? values,int max)
    {
        if(values is null)return null;
        try
        {
            int count=values.Count;
            if(count<0||count>max)return null;
            var rows=new List<T>(count);
            foreach(var value in values)
            {
                if(rows.Count==count)return null;
                rows.Add(value);
            }
            return rows.Count==count&&values.Count==count ? rows.ToArray() : null;
        }
        catch(InvalidOperationException){return null;}
    }

    private static bool ValidId(string? value)=>value is {Length:>0 and <=80}&&
        value[0] is >= 'a' and <= 'z'&&value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    private static bool ValidDigest(string? value)=>value is {Length:64}&&
        value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
