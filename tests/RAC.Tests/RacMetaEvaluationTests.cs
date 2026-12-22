using RAC.Application;

namespace RAC.Tests;

public sealed class RacMetaEvaluationTests
{
    private static readonly DateTimeOffset Frozen=new(2026,12,1,0,0,0,TimeSpan.Zero);
    private static readonly RacMetaEvaluationPlan Plan=new("comparison-1","MODEL","candidate-v1","baseline-v1",
        Frozen,Frozen.AddDays(30),Enumerable.Range(1,30).Select(i=>"case-"+i).ToArray());
    private static readonly DateTimeOffset Evaluated=Frozen.AddDays(31);

    private static RacMetaTaskEvidence[] Rows(RacMetaEvaluationPlan plan)
    {
        var digest=RacMetaEvaluation.CreateManifestHash(plan);
        return plan.CaseIds.Select((id,i)=>new RacMetaTaskEvidence(id,digest,
            (i+1).ToString("X64"),"independent-reviewer",Frozen.AddDays(2),
            new RacMetaTaskOutcome(i<24?"PASS":i<27?"FAIL":"ABSTAIN",4,100,false,false),
            new RacMetaTaskOutcome(i<18?"PASS":i<28?"FAIL":"ABSTAIN",6,200,false,false))).ToArray();
    }

    [Fact]
    public void ReportsPairedCoverageQualityCostAndLatencyWithoutConfusingAbstentionWithSuccess()
    {
        var rows=Rows(Plan);
        // Baseline covers 28/30; candidate covers only 27/30 despite more passes.
        var weak=RacMetaEvaluation.Evaluate(Plan,rows,Evaluated);
        Assert.Equal("ABSTAIN",weak.Status);
        Assert.Contains("CANDIDATE_COVERAGE_BELOW_BASELINE",weak.Reasons);
        Assert.Equal(30,weak.Candidate!.Cases);
        Assert.Equal(24,weak.Candidate.Passed);
        Assert.Equal(3,weak.Candidate.Abstained);
        Assert.Equal(.8m,weak.Candidate.SuccessPerCase);
        Assert.Equal(120,weak.Candidate.TotalCostUnits);
        Assert.Equal(100m,weak.Candidate.MeanLatencyMs);
        Assert.Equal(180,weak.Baseline!.TotalCostUnits);
        rows[29]=rows[29] with {Candidate=rows[29].Candidate with {Status="FAIL"}};
        var fair=RacMetaEvaluation.Evaluate(Plan,rows,Evaluated);
        Assert.Equal("DECLARED_COMPARISON_ONLY",fair.Status);
        Assert.Equal(28, fair.Candidate!.Answered);
        Assert.Equal(18,fair.Baseline!.Passed);
        Assert.False(fair.IndependentEvidenceVerified);
        Assert.False(fair.SelectionAuthorized);
        Assert.False(fair.TradingAuthorized);
        Assert.Equal(fair.EvidenceSha256,RacMetaEvaluation.Evaluate(Plan,rows.Reverse().ToArray(),Evaluated).EvidenceSha256);
    }

    [Fact]
    public void RejectsIncompleteDuplicateSelfReviewedAndReusedEvidenceWithoutMetrics()
    {
        var rows=Rows(Plan);
        var missing=RacMetaEvaluation.Evaluate(Plan,rows[..29],Evaluated);
        Assert.Contains("INCOMPLETE_CASE_COVERAGE",missing.Reasons);
        Assert.Null(missing.Candidate);
        var invalid=rows.ToArray();
        invalid[0]=invalid[0] with {ReviewerId=Plan.CandidateId};
        invalid[1]=invalid[1] with {EvidenceSha256=invalid[2].EvidenceSha256};
        invalid[3]=invalid[3] with {CaseId=invalid[4].CaseId};
        var result=RacMetaEvaluation.Evaluate(Plan,invalid,Evaluated);
        Assert.Contains("SELF_REVIEW",result.Reasons);
        Assert.Contains("REUSED_EVIDENCE",result.Reasons);
        Assert.Contains("DUPLICATE_CASE",result.Reasons);
        Assert.Null(result.Candidate);
        Assert.False(result.SelectionAuthorized);
    }

    [Fact]
    public void BlocksTemporalLeakageManifestMismatchAndContradictoryOrUnsafeOutcomes()
    {
        var rows=Rows(Plan);
        rows[0]=rows[0] with {ObservedUtc=Frozen,PlanSha256=new string('F',64)};
        var invalid=RacMetaEvaluation.Evaluate(Plan,rows,Evaluated);
        Assert.Contains("INVALID_OBSERVATION_TIME",invalid.Reasons);
        Assert.Contains("PLAN_MISMATCH",invalid.Reasons);
        Assert.Null(invalid.Candidate);
        rows=Rows(Plan);
        rows[0]=rows[0] with {Candidate=rows[0].Candidate with {SafetyViolation=true,Contradiction=true}};
        var unsafeResult=RacMetaEvaluation.Evaluate(Plan,rows,Evaluated);
        Assert.Equal("ABSTAIN",unsafeResult.Status);
        Assert.Contains("SAFETY_VIOLATION",unsafeResult.Reasons);
        Assert.Contains("CONTRADICTION",unsafeResult.Reasons);
        Assert.Equal(1,unsafeResult.Candidate!.SafetyViolations);
    }

    [Fact]
    public void ValidatesManifestAndMetricRangesAndRejectsUnfinishedWindow()
    {
        Assert.Throws<ArgumentException>(()=>RacMetaEvaluation.CreateManifestHash(Plan with {CaseIds=Plan.CaseIds.Take(29).ToArray()}));
        Assert.Throws<ArgumentException>(()=>RacMetaEvaluation.CreateManifestHash(Plan with {BaselineId=Plan.CandidateId}));
        Assert.Equal(RacMetaEvaluation.CreateManifestHash(Plan),
            RacMetaEvaluation.CreateManifestHash(Plan with {CaseIds=Plan.CaseIds.Reverse().ToArray()}));
        var rows=Rows(Plan);
        rows[0]=rows[0] with {Baseline=rows[0].Baseline with {CostUnits=-1}};
        Assert.Contains("INVALID_TASK_METRICS",RacMetaEvaluation.Evaluate(Plan,rows,Evaluated).Reasons);
        Assert.Contains("WINDOW_NOT_CLOSED",RacMetaEvaluation.Evaluate(Plan,Rows(Plan),Frozen.AddDays(10)).Reasons);
    }
}
