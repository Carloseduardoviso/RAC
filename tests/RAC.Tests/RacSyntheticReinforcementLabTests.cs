using RAC.Application;
using static RAC.Application.RacSyntheticReinforcementLab;

namespace RAC.Tests;

public sealed class RacSyntheticReinforcementLabTests
{
    private static readonly DateTimeOffset Anchor = new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static readonly Protocol P = new(Anchor, Anchor.AddDays(1), Anchor.AddDays(2),
        Anchor.AddDays(3), Anchor.AddDays(4), 338u, 991u, 256, 60);
    private static FrozenTraining Fit() => Train(P,P.TrainEndUtc);
    private static HoldoutReport Assess() => Evaluate(Fit(),P.HoldoutEndUtc);

    [Fact]
    public void Learns_a_fixed_nonfinancial_navigation_task_and_beats_frozen_random_baseline()
    {
        var trained=Fit();
        var report=Evaluate(trained,P.HoldoutEndUtc);
        Assert.Equal(6,trained.Cells.Count);
        Assert.All(trained.Cells,c=>Assert.True(c.Visits>0));
        foreach(int state in Enumerable.Range(0,3))
        {
            var forward=Assert.Single(trained.Cells,c=>c.State==state&&c.Action==1);
            var backward=Assert.Single(trained.Cells,c=>c.State==state&&c.Action==0);
            Assert.True(forward.Q>backward.Q);
        }
        Assert.Equal(P.HoldoutEpisodes,report.EpisodeCount);
        Assert.Equal(report.EpisodeCount,report.CandidateSuccesses);
        Assert.True(report.CandidateMeanReward>report.BaselineMeanReward);
        Assert.Equal("SYNTHETIC_COMPARISON_ONLY",report.Status);
        Assert.Equal(trained.EvidenceSha256,report.PolicyEvidenceSha256);
        Assert.Equal(64,report.StartStatesSha256.Length);
        Assert.Equal(64,report.EvidenceSha256.Length);
        Assert.False(report.ProspectiveEvidenceAuthenticated);
        Assert.False(report.MarketEvaluated);
        Assert.False(report.RankingAuthorized);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.ExecutionAuthorized);
        Assert.False(report.PromotionAuthorized);
    }

    [Fact]
    public void Reproducible_seeded_training_and_holdout_never_mutate_frozen_policy()
    {
        var a=Fit();
        var b=Train(P with {
            DeclaredUtc=P.DeclaredUtc.ToOffset(TimeSpan.FromHours(-4)),
            TrainStartUtc=P.TrainStartUtc.ToOffset(TimeSpan.FromHours(-4))
        },P.TrainEndUtc.ToOffset(TimeSpan.FromHours(-4)));
        Assert.Equal(a.Cells.ToArray(),b.Cells.ToArray());
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        var before=a.Cells.ToArray();
        var one=Evaluate(a,P.HoldoutEndUtc);
        var two=Evaluate(a,P.HoldoutEndUtc.ToOffset(TimeSpan.FromHours(-4)));
        Assert.Equal(one,two);
        Assert.Equal(before,a.Cells.ToArray());
        Assert.False(a.HoldoutEvaluated);
    }

    [Fact]
    public void Changing_only_holdout_seed_and_count_never_affects_learning()
    {
        var a=Fit();
        var changed=P with {HoldoutSeed=992u,HoldoutEpisodes=61};
        var b=Train(changed,changed.TrainEndUtc);
        Assert.Equal(a.Cells.ToArray(),b.Cells.ToArray());
        Assert.Equal(a.TrainingTransitions,b.TrainingTransitions);
        Assert.Equal(a.TrainingTraceSha256,b.TrainingTraceSha256);
        Assert.NotEqual(a.EvidenceSha256,b.EvidenceSha256);
        Assert.NotEqual(Evaluate(a,P.HoldoutEndUtc).StartStatesSha256,
            Evaluate(b,changed.HoldoutEndUtc).StartStatesSha256);
    }

    [Fact]
    public void One_episode_is_real_bounded_learning_not_a_preprogrammed_policy()
    {
        var tiny=P with {TrainingEpisodes=1};
        var t=Train(tiny,tiny.TrainEndUtc);
        Assert.InRange(t.TrainingTransitions,1,8);
        Assert.Equal(t.TrainingTransitions,t.Cells.Sum(c=>c.Visits));
        Assert.Contains(t.Cells,c=>c.Visits==0&&c.Q==0m);
        Assert.Contains(t.Cells,c=>c.Visits>0&&c.Q!=0m);
        var full=Fit();
        Assert.NotEqual(t.TrainingTraceSha256,full.TrainingTraceSha256);
        Assert.InRange(full.TrainingTransitions,P.TrainingEpisodes,P.TrainingEpisodes*8);
    }

    [Fact]
    public void Fails_closed_on_overlap_retrospective_protocol_and_out_of_window_evaluation()
    {
        Assert.Throws<ArgumentException>(()=>Train(P,P.TrainEndUtc.AddTicks(-1)));
        Assert.Throws<ArgumentException>(()=>Train(P,P.HoldoutStartUtc));
        Assert.Throws<ArgumentException>(()=>Evaluate(Fit(),P.HoldoutEndUtc.AddTicks(-1)));
        Assert.Throws<ArgumentException>(()=>Train(P with {DeclaredUtc=P.TrainStartUtc.AddTicks(1)},P.TrainEndUtc));
        Assert.Throws<ArgumentException>(()=>Train(P with {HoldoutStartUtc=P.TrainEndUtc},P.TrainEndUtc));
        Assert.Throws<ArgumentException>(()=>Train(P with {HoldoutEndUtc=P.HoldoutStartUtc},P.TrainEndUtc));
    }

    [Fact]
    public void Tampered_policy_counts_hash_or_protocol_cannot_be_evaluated()
    {
        var a=Fit();
        var cells=a.Cells.ToArray();
        cells[0]=cells[0] with {Q=cells[0].Q+1m};
        Assert.Throws<ArgumentException>(()=>Evaluate(a with {Cells=cells},P.HoldoutEndUtc));
        Assert.Throws<ArgumentException>(()=>Evaluate(a with {Cells=a.Cells.Reverse().ToArray()},P.HoldoutEndUtc));
        Assert.Throws<ArgumentException>(()=>Evaluate(a with {TrainingTransitions=a.TrainingTransitions-1},P.HoldoutEndUtc));
        Assert.Throws<ArgumentException>(()=>Evaluate(a with {EvidenceSha256=new string('A',64)},P.HoldoutEndUtc));
        Assert.Throws<ArgumentException>(()=>Evaluate(a with {Protocol=P with {HoldoutSeed=992u}},P.HoldoutEndUtc));
        Assert.Throws<ArgumentException>(()=>Evaluate(a with {FrozenUtc=P.HoldoutStartUtc},P.HoldoutEndUtc));
    }

    [Fact]
    public void Rejects_unbounded_or_shared_seed_protocols_and_supports_cancellation()
    {
        foreach(var invalid in new[]{
            P with {TrainingEpisodes=0}, P with {TrainingEpisodes=513},
            P with {HoldoutEpisodes=0}, P with {HoldoutEpisodes=129},
            P with {TrainingSeed=0u}, P with {HoldoutSeed=P.TrainingSeed},
            P with {HoldoutEndUtc=Anchor.AddYears(2)}
        }) Assert.Throws<ArgumentException>(()=>Train(invalid,P.TrainEndUtc));
        using var cts=new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(()=>Train(P,P.TrainEndUtc,cts.Token));
        Assert.Throws<OperationCanceledException>(()=>Evaluate(Fit(),P.HoldoutEndUtc,cts.Token));
    }
}
