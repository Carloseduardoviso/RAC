using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Fixed byte-string evolution on a nonfinancial toy objective.
/// No executable genome, external data, prospective evidence or holdout evaluation.</summary>
public static class RacSyntheticEvolutionLab
{
    private const string Schema="RAC_SYNTHETIC_EVOLUTION_BYTE_V1";
    private const int Target=0xB6;
    public sealed record Protocol(DateTimeOffset DeclaredUtc,DateTimeOffset TrainStartUtc,
        DateTimeOffset TrainEndUtc,DateTimeOffset HoldoutStartUtc,uint Seed,int PopulationSize,
        int Generations,int EvaluationBudget);
    public sealed record Member(int Id,int Generation,byte Genome,int Score,string Kind,
        int? ParentAId,int? ParentBId,int? CrossoverPoint,int? MutationBit);
    public sealed record Result(Protocol Protocol,DateTimeOffset FrozenUtc,string Status,
        int Evaluations,int RemainingBudget,int InitialBestScore,int FinalBestScore,
        IReadOnlyList<Member> Lineage,string EvidenceSha256)
    {
        public bool HoldoutEvaluated=>false;
        public bool ProspectiveEvidenceAuthenticated=>false;
        public bool MarketEvaluated=>false;
        public bool RankingAuthorized=>false;
        public bool ArbitraryCodeExecutionAuthorized=>false;
        public bool TradingAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool PromotionAuthorized=>false;
    }

    public static Result Run(Protocol protocol,DateTimeOffset asOf,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var p=Canonical(protocol);
        var freeze=asOf.ToUniversalTime();
        if(freeze<p.TrainEndUtc||freeze>=p.HoldoutStartUtc)
            throw new ArgumentException("Freeze outside declared training window.",nameof(asOf));

        var rng=new Generator(p.Seed);
        var lineage=new List<Member>(p.PopulationSize*p.Generations);
        var generation=new List<Member>(p.PopulationSize);
        Member Add(int g,byte genome,string kind,int? a=null,int? b=null,int? cut=null,int? bit=null)
        {
            if(lineage.Count>=p.EvaluationBudget)throw new InvalidOperationException("Budget exhausted.");
            var entry=new Member(lineage.Count+1,g,genome,8-BitOperations.PopCount((uint)(genome^Target)),
                kind,a,b,cut,bit);
            lineage.Add(entry);
            return entry;
        }
        for(int i=0;i<p.PopulationSize;i++)
            generation.Add(Add(0,(byte)rng.Next(256),"INITIAL"));
        int initialBest=generation.Max(x=>x.Score);

        for(int g=1;g<p.Generations;g++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parents=generation.OrderByDescending(x=>x.Score).ThenBy(x=>x.Id)
                .Take(p.PopulationSize/2).ToArray();
            var elite=parents[0];
            var next=new List<Member>(p.PopulationSize){Add(g,elite.Genome,"ELITE",elite.Id)};
            for(int slot=1;slot<p.PopulationSize;slot++)
            {
                // Distinct indices in the same frozen previous-generation parent pool.
                int ai=rng.Next(parents.Length);
                int bi=(ai+1+rng.Next(parents.Length-1))%parents.Length;
                var a=parents[ai]; var b=parents[bi];
                int cut=1+rng.Next(7),bit=rng.Next(8);
                int mask=(1<<cut)-1;
                var genome=(byte)(((a.Genome&mask)|(b.Genome&(~mask&255)))^(1<<bit));
                next.Add(Add(g,genome,"CHILD",a.Id,b.Id,cut,bit));
            }
            generation=next;
        }
        int finalBest=generation.Max(x=>x.Score);
        int remaining=p.EvaluationBudget-lineage.Count;
        const string status="SYNTHETIC_EVOLUTION_TRAINING_ONLY";
        var hash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema,Target,Protocol=p,FrozenUtc=freeze,Status=status,Evaluations=lineage.Count,
            RemainingBudget=remaining,InitialBestScore=initialBest,FinalBestScore=finalBest,Lineage=lineage
        })));
        return new(p,freeze,status,lineage.Count,remaining,initialBest,finalBest,Array.AsReadOnly(lineage.ToArray()),hash);
    }

    public static bool Verify(Result result,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if(result is null||result.Lineage is null||result.Lineage.Count is <1 or >128)return false;
        try
        {
            var expected=Run(result.Protocol,result.FrozenUtc,cancellationToken);
            return result.EvidenceSha256==expected.EvidenceSha256&&result.Status==expected.Status&&
                result.Evaluations==expected.Evaluations&&result.RemainingBudget==expected.RemainingBudget&&
                result.InitialBestScore==expected.InitialBestScore&&result.FinalBestScore==expected.FinalBestScore&&
                expected.Lineage.SequenceEqual(result.Lineage);
        }
        catch(ArgumentException){return false;}
    }

    private static Protocol Canonical(Protocol p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if(p.DeclaredUtc==default||p.DeclaredUtc>p.TrainStartUtc||
            p.TrainStartUtc>=p.TrainEndUtc||p.TrainEndUtc>=p.HoldoutStartUtc||
            p.HoldoutStartUtc-p.DeclaredUtc>TimeSpan.FromDays(365)||p.Seed==0||
            p.PopulationSize is <4 or >16||p.Generations is <1 or >16||
            p.EvaluationBudget is <1 or >128||p.PopulationSize*p.Generations>p.EvaluationBudget)
            throw new ArgumentException("Invalid bounded synthetic evolution protocol.",nameof(p));
        return p with {DeclaredUtc=p.DeclaredUtc.ToUniversalTime(),TrainStartUtc=p.TrainStartUtc.ToUniversalTime(),
            TrainEndUtc=p.TrainEndUtc.ToUniversalTime(),HoldoutStartUtc=p.HoldoutStartUtc.ToUniversalTime()};
    }

    private sealed class Generator(uint seed)
    {
        private uint state=seed;
        public int Next(int bound)
        {
            state^=state<<13;state^=state>>17;state^=state<<5;
            return (int)(state%(uint)bound);
        }
    }
}
