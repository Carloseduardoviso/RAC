using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Documents alignment or divergence of reported opinions; not authentication,
/// independence verification, scientific consensus or permission to execute.
/// </summary>
public static class RacCollectiveIntelligence
{
    private const int MaximumRows=1000;
    public sealed record Observation(string ClaimId,string DepartmentId,string SourceId,string SourceSha256,
        DateTimeOffset ObservedUtc,string Stance,RacCollectiveEvidenceClassification.Observation Evidence);
    public sealed record Assessment(string State,IReadOnlyList<string> Reasons,int DistinctSourceGroups,
        int DeclaredDepartments,int DivergentSourceGroups,int SupportingSourceGroups,int OpposingSourceGroups,
        string? EvidenceSha256)
    {
        public bool IndependentEvidenceVerified=>false;
        public bool SharingAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Assessment Evaluate(string claimId,IReadOnlyList<Observation> observations,
        DateTimeOffset asOf,TimeSpan maxAge)
    {
        ArgumentNullException.ThrowIfNull(observations);
        if(!ValidId(claimId)||asOf==default||maxAge<=TimeSpan.Zero||maxAge>TimeSpan.FromDays(31)||
            observations.Count>MaximumRows)
            throw new ArgumentException("Invalid collective evidence dimensions or period.");

        var reasons=new SortedSet<string>(StringComparer.Ordinal);
        var rows=observations.ToArray();
        if(rows.Any(x=>x is null||!ValidId(x.ClaimId)||!ValidId(x.DepartmentId)||!ValidId(x.SourceId)||
            !ValidDigest(x.SourceSha256)||x.ObservedUtc==default||x.Evidence is null||
            x.Stance is not ("SUPPORT" or "OPPOSE" or "UNCERTAIN")))
            return new("ABSTAIN",Array.AsReadOnly(new[]{"INVALID_OBSERVATION"}),0,0,0,0,0,null);

        asOf=asOf.ToUniversalTime();
        var valid=rows.Select(x=>x with{ObservedUtc=x.ObservedUtc.ToUniversalTime()}).Distinct()
            .OrderBy(x=>x.ClaimId,StringComparer.Ordinal).ThenBy(x=>x.DepartmentId,StringComparer.Ordinal)
            .ThenBy(x=>x.SourceId,StringComparer.Ordinal).ThenBy(x=>x.SourceSha256,StringComparer.Ordinal)
            .ThenBy(x=>x.ObservedUtc).ThenBy(x=>x.Stance,StringComparer.Ordinal)
            .ThenBy(x=>x.Evidence.SourceExists).ThenBy(x=>x.Evidence.IntegrityVerified)
            .ThenBy(x=>x.Evidence.ExperimentReproduced).ThenBy(x=>x.Evidence.ScientificEvidenceValidated)
            .ThenBy(x=>x.Evidence.ReviewAuthenticated).ToArray();
        if(valid.Any(x=>x.ClaimId!=claimId))reasons.Add("CLAIM_MISMATCH");
        if(valid.Any(x=>x.ObservedUtc>asOf||asOf-x.ObservedUtc>maxAge))reasons.Add("STALE_OR_FUTURE_EVIDENCE");
        if(valid.Any(x=>RacCollectiveEvidenceClassification.Describe(x.Evidence).IntegrityStatus!="REPORTED_VERIFIED"))
            reasons.Add("INTEGRITY_NOT_REPORTED");

        // A source ID or digest can link copies. Union transitively so A=alias B
        // and B=alias C do not count as two source groups. IDs and digests are
        // declarations only; actual independence is not established.
        var parents=Enumerable.Range(0,valid.Length).ToArray();
        int Root(int index)
        {
            while(parents[index]!=index){parents[index]=parents[parents[index]];index=parents[index];}
            return index;
        }
        var bySource=new Dictionary<string,int>(StringComparer.Ordinal);
        var byDigest=new Dictionary<string,int>(StringComparer.Ordinal);
        void Link(Dictionary<string,int> lookup,string key,int index)
        {
            if(lookup.TryGetValue(key,out var first))parents[Root(index)]=Root(first);
            else lookup.Add(key,index);
        }
        for(var i=0;i<valid.Length;i++)
        {
            Link(bySource,valid[i].SourceId,i);
            Link(byDigest,valid[i].SourceSha256,i);
        }
        var groups=valid.Select((row,index)=>(row,index)).GroupBy(x=>Root(x.index))
            .Select(g=>g.Select(x=>x.row).ToArray()).ToArray();

        if(groups.Length<2)reasons.Add("INSUFFICIENT_SOURCE_GROUPS");
        var departments=valid.Select(x=>x.DepartmentId).Distinct(StringComparer.Ordinal).Count();
        // At least two source groups must have differing departments. Many
        // endorsements of the same group do not increase source count.
        if(departments<2||groups.Length<2)
            reasons.Add("INSUFFICIENT_DEPARTMENTS");
        if(groups.Any(g=>g.Select(x=>x.SourceSha256).Distinct(StringComparer.Ordinal).Count()>1))
            reasons.Add("SOURCE_VERSION_AMBIGUOUS");
        int divergent=groups.Count(g=>g.Any(x=>x.Stance=="SUPPORT")&&g.Any(x=>x.Stance=="OPPOSE"));
        int supporting=groups.Count(g=>g.All(x=>x.Stance=="SUPPORT"));
        int opposing=groups.Count(g=>g.All(x=>x.Stance=="OPPOSE"));
        if(valid.Any(x=>x.Stance=="SUPPORT")&&valid.Any(x=>x.Stance=="OPPOSE"))
            reasons.Add("DIVERGENT_OPINIONS");
        if(valid.Any(x=>x.Stance=="UNCERTAIN"))reasons.Add("UNCERTAIN_OPINIONS");

        var hash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
            Schema="RAC_COLLECTIVE_INTELLIGENCE_V1",claimId,asOf,maxAgeTicks=maxAge.Ticks,Observations=valid
        })));
        var state=reasons.Count>0?"ABSTAIN":opposing==groups.Length?"DECLARED_OPPOSITION_ONLY":"DECLARED_ALIGNMENT_ONLY";
        return new(state,Array.AsReadOnly(reasons.ToArray()),groups.Length,departments,divergent,supporting,opposing,hash);
    }

    private static bool ValidId(string? value)=>value is {Length:>0 and <=100}&&
        value[0] is >= 'a' and <= 'z'&&value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static bool ValidDigest(string? value)=>value is {Length:64}&&value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
}
