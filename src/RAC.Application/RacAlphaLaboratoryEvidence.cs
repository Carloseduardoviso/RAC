using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Declared synthetic multi-domain comparison; no market discovery,
/// hypotheses selected, authority or independently authenticated evidence.</summary>
public static class RacAlphaLaboratoryEvidence
{
    private const int Folds=10, SamplesPerFold=3, Replicates=100;
    private static readonly Domain[] Domains=Enum.GetValues<Domain>();
    private const string Schema="RAC_ALPHA_SYNTHETIC_EVIDENCE_V1";
    public enum Domain { Inefficiency=1,Seasonality=2,Fundamentals=3,Liquidity=4,Degradation=5 }
    public sealed record FoldPlan(string Id,DateTimeOffset TrainStartUtc,DateTimeOffset TrainEndUtc,
        DateTimeOffset HoldoutStartUtc,DateTimeOffset HoldoutEndUtc);
    public sealed record Protocol(string Id,string ManifestSha256,DateTimeOffset DeclaredUtc,uint Seed,
        IReadOnlyList<FoldPlan> Folds);
    public sealed record Sample(decimal CandidateGross,decimal BenchmarkGross,
        decimal CandidateNormalCost,decimal CandidateStressCost,decimal BenchmarkNormalCost,decimal BenchmarkStressCost);
    public sealed record Receipt(Domain Domain,string FoldId,string PlanSha256,string TrainingSha256,
        string HoldoutSha256,DateTimeOffset TrainingFrozenUtc,DateTimeOffset AvailableUtc,IReadOnlyList<Sample> Samples);
    public sealed record Row(Domain Domain,string Status,int ObservationCount,decimal? NormalMeanDifference,
        decimal? StressMeanDifference,decimal? EmpiricalP05,decimal? EmpiricalP95,string? StressResamplingSha256);
    public sealed record Report(string Status,bool FamilyComplete,int ExpectedReceipts,int KnownReceipts,
        IReadOnlyList<Row> Rows,string EvidenceSha256)
    {
        public bool ScientificValidationEstablished=>false;
        public bool IndependentEvidenceAuthenticated=>false;
        public bool MultiplicityCorrected=>false;
        public bool RankingAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool TradingAuthorized=>false;
        public bool PromotionAuthorized=>false;
    }

    public static string ProtocolHash(Protocol protocol)=>Commitment(Canonical(protocol));

    public static Report Assess(Protocol protocol,string expectedProtocolSha256,IReadOnlyList<Receipt> receipts,
        DateTimeOffset asOf)
    {
        var p=Canonical(protocol);
        var planHash=Commitment(p);
        ArgumentNullException.ThrowIfNull(receipts);
        if(planHash!=expectedProtocolSha256||asOf==default)
            throw new ArgumentException("Invalid protocol commitment or cutoff.");
        var end=p.Folds[^1].HoldoutEndUtc;
        const int expectedCount=5*Folds;
        var known=new List<Receipt>();
        Report Finish(string status,Row[] rows,bool complete=false)
        {
            var evidence=Hash(new {Schema,Plan=planHash,Status=status,Known=known.Count,
                Receipts=known.Select(r=>new {r.Domain,r.FoldId,r.TrainingSha256,r.HoldoutSha256,
                    r.TrainingFrozenUtc,r.AvailableUtc,Samples=r.Samples.Select(CanonicalSample)}),
                Rows=rows.Select(r=>new {r.Domain,r.Status,r.ObservationCount,
                    Normal=Text(r.NormalMeanDifference),Stress=Text(r.StressMeanDifference),
                    P05=Text(r.EmpiricalP05),P95=Text(r.EmpiricalP95),r.StressResamplingSha256})});
            return new(status,complete,expectedCount,known.Count,Array.AsReadOnly(rows),evidence);
        }
        static Row[] Empty(string status)=>Domains.Select(d=>new Row(d,status,0,null,null,null,null,null)).ToArray();
        if(asOf<end)
            return Finish("WINDOW_PENDING",Empty("WINDOW_PENDING"));
        if(receipts.Count>100||receipts.Any(r=>r is null))
            throw new ArgumentException("Receipt capacity or envelope invalid.",nameof(receipts));
        var byFold=p.Folds.ToDictionary(f=>f.Id,StringComparer.Ordinal);
        var seen=new HashSet<(Domain,string)>();
        var hashes=new HashSet<string>(StringComparer.Ordinal);
        // Do not inspect unavailable receipt payloads.
        foreach(var receipt in receipts.Where(r=>r.AvailableUtc<=asOf))
        {
            var r=receipt;
            if(!Enum.IsDefined(r.Domain)||r.FoldId is null||!byFold.TryGetValue(r.FoldId,out var fold)||
                !seen.Add((r.Domain,r.FoldId))||r.PlanSha256!=planHash||
                !Digest(r.TrainingSha256)||!Digest(r.HoldoutSha256)||!hashes.Add(r.TrainingSha256)||
                !hashes.Add(r.HoldoutSha256)||r.TrainingFrozenUtc<fold.TrainEndUtc||
                r.TrainingFrozenUtc>=fold.HoldoutStartUtc||r.AvailableUtc<fold.HoldoutEndUtc||
                r.Samples is null||r.Samples.Count!=SamplesPerFold||r.Samples.Any(s=>!ValidSample(s)))
                throw new ArgumentException("Invalid, duplicate or premature evidence.",nameof(receipts));
            known.Add(r with {TrainingFrozenUtc=r.TrainingFrozenUtc.ToUniversalTime(),
                AvailableUtc=r.AvailableUtc.ToUniversalTime(),Samples=Array.AsReadOnly(r.Samples.ToArray())});
        }
        known=known.OrderBy(r=>r.Domain).ThenBy(r=>r.FoldId,StringComparer.Ordinal).ToList();
        if(known.Count!=expectedCount)
            return Finish("INCOMPLETE_FAMILY_ABSTAIN",Empty("INCOMPLETE_FAMILY_ABSTAIN"));

        var rows=new List<Row>();
        foreach(var domain in Domains)
        {
            var domainReceipts=known.Where(r=>r.Domain==domain).ToArray();
            uint seed=p.Seed^unchecked(0x9E3779B9u*(uint)domain);
            if(seed==0)seed=(uint)domain;
            var blockPlan=new RacBlockResampling.ResamplingPlan(
                "alpha-"+p.Id.ToLowerInvariant()+"-"+domain.ToString().ToLowerInvariant(),"stress-difference",
                SamplesPerFold,Replicates,seed,p.DeclaredUtc,end,
                p.Folds.Select(f=>f.Id.ToLowerInvariant()).ToArray());
            var blockHash=RacBlockResampling.CreatePlanHash(blockPlan);
            var blocks=domainReceipts.Select(r=>new RacBlockResampling.Block(r.FoldId.ToLowerInvariant(),
                blockHash,r.HoldoutSha256,byFold[r.FoldId].HoldoutEndUtc,
                r.Samples.Select(s=>CanonicalDecimal(Difference(s,true))).ToArray())).ToArray();
            var assessment=RacBlockResampling.Analyze(blockPlan,blocks,asOf);
            var normal=domainReceipts.SelectMany(r=>r.Samples).Average(s=>Difference(s,false));
            rows.Add(new(domain,assessment.ObservedMean>0m?"DESCRIPTIVE_STRESS_POSITIVE":"DESCRIPTIVE_STRESS_NONPOSITIVE",
                assessment.ObservationCount,normal,assessment.ObservedMean,assessment.EmpiricalP05,
                assessment.EmpiricalP95,assessment.ResamplingSha256));
        }
        return Finish("SYNTHETIC_DESCRIPTIVE_ONLY",rows.ToArray(),true);
    }

    private static decimal Difference(Sample s,bool stress)=>
        (s.CandidateGross-(stress?s.CandidateStressCost:s.CandidateNormalCost))-
        (s.BenchmarkGross-(stress?s.BenchmarkStressCost:s.BenchmarkNormalCost));

    private static Protocol Canonical(Protocol p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if(!Id(p.Id,64)||!p.Id.StartsWith("SYNTH-",StringComparison.Ordinal)||p.Id.Length<=6||
            !Digest(p.ManifestSha256)||p.DeclaredUtc==default||p.Seed==0||
            p.Folds is null||p.Folds.Count!=Folds||p.Folds.Any(f=>f is null||!Id(f.Id,32)||
                p.DeclaredUtc>f.TrainStartUtc||f.TrainStartUtc>=f.TrainEndUtc||
                f.TrainEndUtc>=f.HoldoutStartUtc||f.HoldoutStartUtc>=f.HoldoutEndUtc||
                f.HoldoutEndUtc-p.DeclaredUtc>TimeSpan.FromDays(365)))
            throw new ArgumentException("Invalid synthetic family schedule.");
        var folds=p.Folds.Select(f=>f with{TrainStartUtc=f.TrainStartUtc.ToUniversalTime(),
            TrainEndUtc=f.TrainEndUtc.ToUniversalTime(),HoldoutStartUtc=f.HoldoutStartUtc.ToUniversalTime(),
            HoldoutEndUtc=f.HoldoutEndUtc.ToUniversalTime()}).OrderBy(f=>f.HoldoutStartUtc).ToArray();
        if(folds.Select(f=>f.Id).Distinct(StringComparer.Ordinal).Count()!=Folds||
            folds.Zip(folds.Skip(1)).Any(pair=>pair.First.HoldoutEndUtc>pair.Second.HoldoutStartUtc))
            throw new ArgumentException("Overlapping or duplicate holdout schedule.");
        return p with {DeclaredUtc=p.DeclaredUtc.ToUniversalTime(),Folds=Array.AsReadOnly(folds)};
    }

    private static bool ValidSample(Sample? s)=>s is not null&&
        s.CandidateGross is >=-1m and <=1m&&s.BenchmarkGross is >=-1m and <=1m&&
        s.CandidateNormalCost is >=0m and <=1m&&s.BenchmarkNormalCost is >=0m and <=1m&&
        s.CandidateStressCost>=s.CandidateNormalCost&&s.CandidateStressCost<=1m&&
        s.BenchmarkStressCost>=s.BenchmarkNormalCost&&s.BenchmarkStressCost<=1m;
    private static object CanonicalSample(Sample s)=>new {CandidateGross=Text(s.CandidateGross),
        BenchmarkGross=Text(s.BenchmarkGross),CandidateNormalCost=Text(s.CandidateNormalCost),
        CandidateStressCost=Text(s.CandidateStressCost),BenchmarkNormalCost=Text(s.BenchmarkNormalCost),
        BenchmarkStressCost=Text(s.BenchmarkStressCost)};
    private static string Commitment(Protocol p)=>Hash(new {Schema,Protocol=p,Domains,SamplesPerFold,Replicates,
        Method="PAIRED_STRESS_DIFFERENCE_BLOCK_RESAMPLING"});
    private static string? Text(decimal? value)=>value?.ToString("G29",CultureInfo.InvariantCulture);
    private static decimal CanonicalDecimal(decimal value)=>decimal.Parse(Text(value)!,NumberStyles.Float,CultureInfo.InvariantCulture);
    private static bool Id(string? value,int max)=>value is not null&&value.Length>=1&&value.Length<=max&&
        value[0] is >= 'A' and <= 'Z'&&value.All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');
    private static bool Digest(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string Hash<T>(T item)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(item)));
}
