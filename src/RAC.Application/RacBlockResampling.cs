using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

// Reproducible descriptive resampling of generic declared measurements.
// Does not establish sampling independence, inferential coverage, or predictive validity.
public static class RacBlockResampling
{
    private const int MaximumBlocks=200;
    private const int MaximumObservationsPerBlock=250;
    private const string Method="XORSHIFT32_BLOCK_RESAMPLING_NEAREST_RANK_V1";

    public sealed record ResamplingPlan(string StudyId,string MetricId,int ObservationsPerBlock,
        int Replicates,uint Seed,DateTimeOffset FrozenUtc,DateTimeOffset WindowEndUtc,
        IReadOnlyList<string> BlockIds);
    public sealed record Block(string BlockId,string PlanSha256,string EvidenceSha256,
        DateTimeOffset ObservedUtc,IReadOnlyList<decimal> Values);
    public sealed record Assessment(string PlanSha256,string EvidenceSha256,string ResamplingSha256,
        string MethodId,int BlockCount,int ObservationCount,int Replicates,
        decimal ObservedMean,decimal EmpiricalP05,decimal EmpiricalP95)
    {
        public bool CausalEffectEstablished=>false;
        public bool ConfidenceCoverageVerified=>false;
        public bool IndependenceVerified=>false;
        public bool ScientificValidationEstablished=>false;
        public bool TradingAuthorized=>false;
    }

    public static string CreatePlanHash(ResamplingPlan plan)=>PlanHash(Validate(plan));

    public static Assessment Analyze(ResamplingPlan plan,IReadOnlyList<Block> blocks,DateTimeOffset asOf)
    {
        var canonical=Validate(plan);
        ArgumentNullException.ThrowIfNull(blocks);
        if(asOf<canonical.WindowEndUtc||blocks.Count!=canonical.BlockIds.Count)
            throw new ArgumentException("Closed window and complete declared block coverage required.");
        var planHash=PlanHash(canonical);
        var rows=blocks.ToArray();
        if(rows.Length!=canonical.BlockIds.Count||rows.Any(b=>b is null||!Id(b.BlockId)||
            b.PlanSha256!=planHash||!Digest(b.EvidenceSha256)||b.ObservedUtc<=canonical.FrozenUtc||
            b.ObservedUtc>canonical.WindowEndUtc||b.Values is null||b.Values.Count!=canonical.ObservationsPerBlock)||
            rows.Select(b=>b.BlockId).Distinct(StringComparer.Ordinal).Count()!=rows.Length||
            rows.Select(b=>b.EvidenceSha256).Distinct(StringComparer.Ordinal).Count()!=rows.Length||
            !rows.Select(b=>b.BlockId).ToHashSet(StringComparer.Ordinal).SetEquals(canonical.BlockIds))
            throw new ArgumentException("Invalid declared blocks or evidence binding.");

        // Snapshot each bounded block before calculating; values are ordered observations
        // within a block. This does not prove disjoint observations or independent sampling.
        rows=rows.OrderBy(b=>b.BlockId,StringComparer.Ordinal)
            .Select(b=>b with{ObservedUtc=b.ObservedUtc.ToUniversalTime(),
                Values=Array.AsReadOnly(b.Values.ToArray())}).ToArray();
        if(rows.Any(b=>b.Values.Count!=canonical.ObservationsPerBlock||
            b.Values.Any(v=>v is < -1_000_000m or >1_000_000m)))
            throw new ArgumentException("Invalid measurement bounds.");
        var totals=rows.Select(row=>row.Values.Sum()).ToArray();
        var count=rows.Length*canonical.ObservationsPerBlock;
        var observed=totals.Sum()/count;
        var samples=new decimal[canonical.Replicates];
        var random=new Generator(canonical.Seed);
        for(var replicate=0;replicate<samples.Length;replicate++)
        {
            decimal total=0;
            for(var draw=0;draw<rows.Length;draw++)
                total+=totals[random.Below(rows.Length)];
            samples[replicate]=total/count;
        }
        var evidenceHash=Hash(new{Schema="RAC_BLOCK_EVIDENCE_V1",PlanSha256=planHash,Blocks=rows});
        // Hash the ordered simulated means, not just the two reported quantiles.
        var resamplingHash=Hash(new{Schema="RAC_BLOCK_REPLICATES_V1",Means=samples});
        Array.Sort(samples);
        var rank05=(samples.Length*5+99)/100-1;
        var rank95=(samples.Length*95+99)/100-1;
        return new(planHash,evidenceHash,resamplingHash,Method,rows.Length,count,canonical.Replicates,
            observed,samples[rank05],samples[rank95]);
    }

    private static ResamplingPlan Validate(ResamplingPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if(!Id(plan.StudyId)||!Id(plan.MetricId)||plan.ObservationsPerBlock is <3 or >MaximumObservationsPerBlock||
            plan.Replicates is <100 or >5000||plan.Seed==0||plan.FrozenUtc==default||
            plan.WindowEndUtc<=plan.FrozenUtc||plan.WindowEndUtc-plan.FrozenUtc>TimeSpan.FromDays(366)||
            plan.BlockIds is null||plan.BlockIds.Count is <10 or >MaximumBlocks)
            throw new ArgumentException("Invalid resampling protocol.");
        var ids=plan.BlockIds.ToArray();
        if(ids.Length is <10 or >MaximumBlocks||ids.Any(id=>!Id(id))||
            ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length)
            throw new ArgumentException("Declared block identities must be valid and unique.");
        return plan with{FrozenUtc=plan.FrozenUtc.ToUniversalTime(),WindowEndUtc=plan.WindowEndUtc.ToUniversalTime(),
            BlockIds=Array.AsReadOnly(ids.OrderBy(id=>id,StringComparer.Ordinal).ToArray())};
    }

    private static string PlanHash(ResamplingPlan plan)=>Hash(new{Schema="RAC_BLOCK_PLAN_V1",MethodId=Method,Plan=plan});
    private static string Hash<T>(T item)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(item)));
    private static bool Id(string? value)=>value is {Length:>0 and <=96}&&value[0] is >= 'a' and <= 'z'&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static bool Digest(string? value)=>value is {Length:64}&&
        value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');

    // Pinned deterministic noncryptographic PRNG, for synthetic numeric experiments only.
    // Nonzero xorshift32 cycles over 1..2^32-1. Rejection sampling avoids modulo bias
    // by using its exact output range minus one rather than assuming 2^32 outputs.
    private sealed class Generator(uint seed)
    {
        private uint state=seed;
        private uint Next()
        {
            state^=state<<13;
            state^=state>>17;
            state^=state<<5;
            return state;
        }
        public int Below(int bound)
        {
            var range=(ulong)uint.MaxValue;
            var limit=range/(uint)bound*(uint)bound;
            ulong value;
            do{value=(ulong)Next()-1;}while(value>=limit);
            return (int)(value%(uint)bound);
        }
    }
}
