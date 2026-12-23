using RAC.Application;
using static RAC.Application.RacAlphaLaboratoryEvidence;
using AlphaDomain = RAC.Application.RacAlphaLaboratoryEvidence.Domain;

namespace RAC.Tests;

public sealed class RacAlphaLaboratoryEvidenceTests
{
    private static readonly DateTimeOffset T=new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static readonly string Manifest=new('F',64);
    private static readonly Protocol P=new("SYNTH-LAB",Manifest,T,789u,
        Enumerable.Range(1,10).Select(i=>new FoldPlan($"F{i:D2}",T.AddDays(i*3-2),T.AddDays(i*3-1),
            T.AddDays(i*3),T.AddDays(i*3+1))).ToArray());
    private static readonly DateTimeOffset End=P.Folds[^1].HoldoutEndUtc;
    private static readonly Sample Positive=new(.2m,0m,.01m,.02m,.01m,.02m);
    private static readonly Sample CostSensitive=new(.05m,0m,.01m,.10m,.01m,.01m);
    private static Receipt[] Data(Protocol p)
    {
        int n=0;
        return Enum.GetValues<AlphaDomain>().SelectMany(domain=>p.Folds.Select(f=>
        {
            string train=(++n).ToString("X64");
            string heldout=(++n).ToString("X64");
            return new Receipt(domain,f.Id,ProtocolHash(p),train,heldout,f.TrainEndUtc,f.HoldoutEndUtc,
                Enumerable.Repeat(domain==AlphaDomain.Liquidity?CostSensitive:Positive,3).ToArray());
        })).ToArray();
    }
    private static Report Run(IReadOnlyList<Receipt> rows)=>Assess(P,ProtocolHash(P),rows,End);

    [Fact]
    public void Complete_declared_domains_use_paired_costs_and_existing_block_resampling_without_authority()
    {
        var r=Run(Data(P));
        Assert.Equal("SYNTHETIC_DESCRIPTIVE_ONLY",r.Status);
        Assert.True(r.FamilyComplete);
        Assert.Equal(50,r.ExpectedReceipts);
        Assert.Equal(50,r.KnownReceipts);
        Assert.Equal(Enum.GetValues<AlphaDomain>(),r.Rows.Select(row=>row.Domain));
        var liquidity=Assert.Single(r.Rows,row=>row.Domain==AlphaDomain.Liquidity);
        Assert.Equal(.05m,liquidity.NormalMeanDifference);
        Assert.Equal(-.04m,liquidity.StressMeanDifference);
        Assert.Equal("DESCRIPTIVE_STRESS_NONPOSITIVE",liquidity.Status);
        Assert.Equal(-.04m,liquidity.EmpiricalP05);
        Assert.Equal(-.04m,liquidity.EmpiricalP95);
        Assert.All(r.Rows.Where(row=>row.Domain!=AlphaDomain.Liquidity),row=>
        {
            Assert.Equal(.2m,row.NormalMeanDifference);
            Assert.Equal(.2m,row.StressMeanDifference);
            Assert.Equal(30,row.ObservationCount);
            Assert.Equal(64,row.StressResamplingSha256!.Length);
        });
        Assert.False(r.ScientificValidationEstablished);
        Assert.False(r.IndependentEvidenceAuthenticated);
        Assert.False(r.MultiplicityCorrected);
        Assert.False(r.RankingAuthorized);
        Assert.False(r.ExecutionAuthorized);
        Assert.False(r.TradingAuthorized);
        Assert.False(r.PromotionAuthorized);
        Assert.Equal(64,r.EvidenceSha256.Length);
    }

    [Fact]
    public void Missing_fold_blocks_all_domain_metrics_without_dropping_population()
    {
        var r=Run(Data(P).Skip(1).ToArray());
        Assert.Equal("INCOMPLETE_FAMILY_ABSTAIN",r.Status);
        Assert.False(r.FamilyComplete);
        Assert.Equal(50,r.ExpectedReceipts);
        Assert.Equal(49,r.KnownReceipts);
        Assert.Equal(5,r.Rows.Count);
        Assert.All(r.Rows,row=>
        {
            Assert.Null(row.StressMeanDifference); Assert.Null(row.NormalMeanDifference);
            Assert.Null(row.StressResamplingSha256);
        });
    }

    [Fact]
    public void Unavailable_holdout_is_invisible_before_cutoff_and_before_family_close()
    {
        var rows=Data(P);
        var missing=Run(rows.Skip(1).ToArray());
        var future=rows[0] with {AvailableUtc=End.AddTicks(1),PlanSha256="INVALID FUTURE"};
        Assert.Equal(missing.EvidenceSha256,Run([.. rows.Skip(1),future]).EvidenceSha256);
        var before=Assess(P,ProtocolHash(P),rows,End.AddTicks(-1));
        var empty=Assess(P,ProtocolHash(P),[],End.AddTicks(-1));
        Assert.Equal("WINDOW_PENDING",before.Status);
        Assert.Equal(empty.EvidenceSha256,before.EvidenceSha256);
        Assert.Equal(0,before.KnownReceipts);
    }

    [Fact]
    public void Cross_domain_duplicates_lookahead_and_malformed_costs_fail_closed()
    {
        var rows=Data(P);
        var f=P.Folds[0];
        foreach(var invalid in new[]{
            rows[0] with {TrainingFrozenUtc=f.HoldoutStartUtc},
            rows[0] with {AvailableUtc=f.HoldoutEndUtc.AddTicks(-1)},
            rows[0] with {TrainingSha256=rows[1].HoldoutSha256},
            rows[0] with {HoldoutSha256=rows[1].HoldoutSha256},
            rows[0] with {PlanSha256=Manifest},
            rows[0] with {Domain=(AlphaDomain)999},
            rows[0] with {Samples=[Positive,Positive]},
            rows[0] with {Samples=[Positive with {CandidateStressCost=-.01m},Positive,Positive]},
            rows[0] with {Samples=[Positive with {CandidateStressCost=.001m},Positive,Positive]}
        }) Assert.Throws<ArgumentException>(()=>Run([invalid,.. rows.Skip(1)]));
        Assert.Throws<ArgumentException>(()=>Run([..rows,rows[0]]));
    }

    [Fact]
    public void Canonical_order_and_offsets_reproduce_protocol_and_report()
    {
        var p=P with {DeclaredUtc=T.ToOffset(TimeSpan.FromHours(-4)),Folds=P.Folds.Reverse().ToArray()};
        Assert.Equal(ProtocolHash(P),ProtocolHash(p));
        var a=Run(Data(P));
        var rows=Data(P).Reverse().Select(r=>r with {AvailableUtc=r.AvailableUtc.ToOffset(TimeSpan.FromHours(-4)),
            TrainingFrozenUtc=r.TrainingFrozenUtc.ToOffset(TimeSpan.FromHours(-4))}).ToArray();
        var b=Assess(p,ProtocolHash(P),rows,End.ToOffset(TimeSpan.FromHours(-4)));
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        Assert.Equal(a.Rows.Select(r=>r.StressResamplingSha256),b.Rows.Select(r=>r.StressResamplingSha256));
    }

    [Fact]
    public void Refuses_retrospective_or_overlapping_folds_and_nonfictional_identity()
    {
        var fs=P.Folds.ToArray();
        fs[1]=fs[1] with {HoldoutStartUtc=fs[0].HoldoutStartUtc,TrainEndUtc=fs[0].TrainEndUtc,
            TrainStartUtc=fs[0].TrainStartUtc,HoldoutEndUtc=fs[0].HoldoutEndUtc};
        Assert.Throws<ArgumentException>(()=>ProtocolHash(P with {Folds=fs}));
        Assert.Throws<ArgumentException>(()=>ProtocolHash(P with {DeclaredUtc=P.Folds[0].TrainStartUtc.AddTicks(1)}));
        Assert.Throws<ArgumentException>(()=>ProtocolHash(P with {Id="ACTUAL-STUDY"}));
        Assert.Throws<ArgumentException>(()=>ProtocolHash(P with {Folds=P.Folds.Take(9).ToArray()}));
        Assert.Throws<ArgumentException>(()=>Assess(P,Manifest,Data(P),End));
    }
}
