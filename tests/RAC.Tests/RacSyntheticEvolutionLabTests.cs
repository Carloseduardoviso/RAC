using System.Numerics;
using RAC.Application;
using static RAC.Application.RacSyntheticEvolutionLab;

namespace RAC.Tests;

public sealed class RacSyntheticEvolutionLabTests
{
    private static readonly DateTimeOffset T=new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static readonly Protocol P=new(T,T.AddDays(1),T.AddDays(2),T.AddDays(3),338u,8,8,64);
    private static Result Fit()=>Run(P,P.TrainEndUtc);

    [Fact]
    public void Real_evolution_uses_budget_and_retains_best_toy_fitness_without_financial_authority()
    {
        var r=Fit();
        Assert.Equal("SYNTHETIC_EVOLUTION_TRAINING_ONLY",r.Status);
        Assert.Equal(64,r.Evaluations);
        Assert.Equal(0,r.RemainingBudget);
        Assert.Equal(64,r.Lineage.Count);
        Assert.Equal(Enumerable.Range(1,64),r.Lineage.Select(c=>c.Id));
        var generations=r.Lineage.GroupBy(c=>c.Generation).ToArray();
        Assert.Equal(8,generations.Length);
        Assert.All(generations,g=>Assert.Equal(8,g.Count()));
        var best=generations.Select(g=>g.Max(c=>c.Score)).ToArray();
        Assert.Equal(best.First(),r.InitialBestScore);
        Assert.Equal(best.Last(),r.FinalBestScore);
        Assert.True(best.Last()>best.First());
        Assert.Equal(best.Order().ToArray(),best);
        Assert.All(r.Lineage,c=>Assert.Equal(8-BitOperations.PopCount((uint)(c.Genome^0xB6)),c.Score));
        Assert.False(r.HoldoutEvaluated);
        Assert.False(r.ProspectiveEvidenceAuthenticated);
        Assert.False(r.MarketEvaluated);
        Assert.False(r.RankingAuthorized);
        Assert.False(r.ArbitraryCodeExecutionAuthorized);
        Assert.False(r.TradingAuthorized);
        Assert.False(r.ExecutionAuthorized);
        Assert.False(r.PromotionAuthorized);
        Assert.Equal(64,r.EvidenceSha256.Length);
        Assert.True(Verify(r));
    }

    [Fact]
    public void Every_child_reconstructs_exactly_from_previous_generation_and_fixed_mutation()
    {
        var r=Fit();
        foreach(var c in r.Lineage)
        {
            if(c.Generation==0)
            {
                Assert.Equal("INITIAL",c.Kind);
                Assert.Null(c.ParentAId); Assert.Null(c.ParentBId);
                Assert.Null(c.CrossoverPoint); Assert.Null(c.MutationBit);
                continue;
            }
            var previous=r.Lineage.Where(x=>x.Generation==c.Generation-1).ToArray();
            var a=Assert.Single(previous,x=>x.Id==c.ParentAId);
            if(c.Kind=="ELITE")
            {
                Assert.Equal(previous.OrderByDescending(x=>x.Score).ThenBy(x=>x.Id).First().Id,a.Id);
                Assert.Equal(c.Genome,a.Genome);
                Assert.Null(c.ParentBId); Assert.Null(c.CrossoverPoint); Assert.Null(c.MutationBit);
            }
            else
            {
                Assert.Equal("CHILD",c.Kind);
                var b=Assert.Single(previous,x=>x.Id==c.ParentBId);
                Assert.NotEqual(a.Id,b.Id);
                var pool=previous.OrderByDescending(x=>x.Score).ThenBy(x=>x.Id).Take(P.PopulationSize/2).ToArray();
                Assert.Contains(a,pool); Assert.Contains(b,pool);
                int cut=Assert.IsType<int>(c.CrossoverPoint);
                int bit=Assert.IsType<int>(c.MutationBit);
                Assert.InRange(cut,1,7); Assert.InRange(bit,0,7);
                int low=(1<<cut)-1;
                int mixed=(a.Genome&low)|(b.Genome&(~low&255));
                Assert.Equal((byte)(mixed^(1<<bit)),c.Genome);
            }
        }
        Assert.All(r.Lineage.GroupBy(c=>c.Generation).Skip(1),g=>Assert.Single(g,c=>c.Kind=="ELITE"));
    }

    [Fact]
    public void Canonical_time_and_seed_reproduce_lineage_and_evidence()
    {
        var a=Fit();
        var b=Run(P with {DeclaredUtc=P.DeclaredUtc.ToOffset(TimeSpan.FromHours(-4))},
            P.TrainEndUtc.ToOffset(TimeSpan.FromHours(-4)));
        Assert.Equal(a.Lineage.ToArray(),b.Lineage.ToArray());
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        var changed=Run(P with {Seed=339u},P.TrainEndUtc);
        Assert.NotEqual(a.EvidenceSha256,changed.EvidenceSha256);
        Assert.NotEqual(a.Lineage.Take(8).Select(x=>x.Genome).ToArray(),changed.Lineage.Take(8).Select(x=>x.Genome).ToArray());
        Assert.True(Verify(changed));
    }

    [Fact]
    public void Tight_budget_and_initial_only_are_honestly_counted()
    {
        var p=P with {Generations=1,EvaluationBudget=9};
        var r=Run(p,p.TrainEndUtc);
        Assert.Equal(8,r.Evaluations);
        Assert.Equal(1,r.RemainingBudget);
        Assert.Equal(r.InitialBestScore,r.FinalBestScore);
        Assert.All(r.Lineage,c=>Assert.Equal("INITIAL",c.Kind));
        Assert.Throws<ArgumentException>(()=>Run(P with {EvaluationBudget=63},P.TrainEndUtc));
        Assert.Throws<ArgumentException>(()=>Run(P with {PopulationSize=16,Generations=9,EvaluationBudget=128},P.TrainEndUtc));
    }

    [Fact]
    public void Rejects_rewritten_lineage_counts_genomes_parent_and_protocol()
    {
        var a=Fit();
        var cells=a.Lineage.ToArray();
        cells[9]=cells[9] with {Genome=(byte)(cells[9].Genome^1),ParentAId=64};
        Assert.False(Verify(a with {Lineage=cells}));
        Assert.False(Verify(a with {Lineage=a.Lineage.Reverse().ToArray()}));
        Assert.False(Verify(a with {Evaluations=63}));
        Assert.False(Verify(a with {FinalBestScore=9}));
        Assert.False(Verify(a with {EvidenceSha256=new string('A',64)}));
        Assert.False(Verify(a with {Protocol=P with {Seed=339u}}));
        Assert.False(Verify(a with {FrozenUtc=P.HoldoutStartUtc}));
    }

    [Fact]
    public void Rejects_invalid_or_retrospective_protocol_and_sealed_holdout()
    {
        foreach(var bad in new[]{
            P with {DeclaredUtc=P.TrainStartUtc.AddTicks(1)},
            P with {TrainEndUtc=P.TrainStartUtc},
            P with {HoldoutStartUtc=P.TrainEndUtc},
            P with {HoldoutStartUtc=T.AddYears(2)},
            P with {PopulationSize=3},P with {PopulationSize=17},
            P with {Generations=0},P with {Generations=17},
            P with {Seed=0u},P with {EvaluationBudget=129}
        }) Assert.Throws<ArgumentException>(()=>Run(bad,P.TrainEndUtc));
        Assert.Throws<ArgumentException>(()=>Run(P,P.TrainEndUtc.AddTicks(-1)));
        Assert.Throws<ArgumentException>(()=>Run(P,P.HoldoutStartUtc));
        using var cts=new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(()=>Run(P,P.TrainEndUtc,cts.Token));
        Assert.Throws<OperationCanceledException>(()=>Verify(Fit(),cts.Token));
    }
}
