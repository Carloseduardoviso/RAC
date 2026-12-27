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

    private static readonly RacMetaEvaluationPlan Next = Plan with
    {
        Id="comparison-2",FrozenUtc=Plan.WindowEndUtc,WindowEndUtc=Plan.WindowEndUtc.AddDays(30)
    };
    private static readonly DateTimeOffset Compared = Next.WindowEndUtc.AddDays(1);

    private static RacMetaTaskEvidence[] WindowRows(RacMetaEvaluationPlan plan, bool current)
    {
        var digest=RacMetaEvaluation.CreateManifestHash(plan);
        return plan.CaseIds.Select((id,i)=>new RacMetaTaskEvidence(id,digest,
            (i+1+(current?100:0)).ToString("X64"),"independent-reviewer",plan.FrozenUtc.AddDays(2),
            new RacMetaTaskOutcome(i<(current?25:20)?"PASS":current&&i==29?"ABSTAIN":"FAIL",
                current?3:5,current?100:120,false,false),
            new RacMetaTaskOutcome(i<(current?20:18)?"PASS":current&&i>=28?"ABSTAIN":"FAIL",
                current?5:6,current?160:200,false,false))).ToArray();
    }

    [Fact]
    public void Stage19_compares_relative_changes_across_closed_repeat_windows_without_authority()
    {
        var result=RacMetaEvaluation.CompareWindows(Plan,WindowRows(Plan,false),Next,WindowRows(Next,true),Compared);
        Assert.Equal("DECLARED_WINDOW_COMPARISON_ONLY",result.Status);
        Assert.Empty(result.Reasons);
        Assert.NotNull(result.PreviousGap);
        Assert.NotNull(result.CurrentGap);
        Assert.NotNull(result.GapChange);
        Assert.InRange(result.PreviousGap!.SuccessPerCase,0.066666m,0.066667m);
        Assert.InRange(result.CurrentGap!.SuccessPerCase,0.166666m,0.166667m);
        Assert.InRange(result.GapChange!.SuccessPerCase,0.099999m,0.100001m);
        Assert.Equal(0m,result.PreviousGap.CoveragePerCase);
        Assert.InRange(result.GapChange.CoveragePerCase,0.033333m,0.033334m);
        Assert.Equal(-1m,result.PreviousGap.CostUnitsPerCase);
        Assert.Equal(-2m,result.CurrentGap.CostUnitsPerCase);
        Assert.Equal(-1m,result.GapChange.CostUnitsPerCase);
        Assert.Equal(-80m,result.PreviousGap.MeanLatencyMs);
        Assert.Equal(-60m,result.CurrentGap.MeanLatencyMs);
        Assert.Equal(20m,result.GapChange.MeanLatencyMs);
        Assert.Matches("^[0-9A-F]{64}$",result.ComparisonSha256!);
        Assert.False(result.IndependentEvidenceVerified);
        Assert.False(result.SelectionAuthorized);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Stage19_canonical_window_comparison_binds_evidence_and_excludes_no_changed_values()
    {
        var previous=WindowRows(Plan,false);
        var current=WindowRows(Next,true);
        var expected=RacMetaEvaluation.CompareWindows(Plan,previous,Next,current,Compared);
        var offset=TimeSpan.FromHours(-4);
        var reordered=RacMetaEvaluation.CompareWindows(
            Plan with { CaseIds=Plan.CaseIds.Reverse().ToArray(),FrozenUtc=Plan.FrozenUtc.ToOffset(offset) },
            previous.Reverse().Select(x=>x with {ObservedUtc=x.ObservedUtc.ToOffset(offset)}).ToArray(),
            Next with { CaseIds=Next.CaseIds.Reverse().ToArray(),WindowEndUtc=Next.WindowEndUtc.ToOffset(offset) },
            current.Reverse().ToArray(),Compared.ToOffset(offset));
        Assert.Equal(expected.ComparisonSha256,reordered.ComparisonSha256);
        Assert.Equal(expected.GapChange,reordered.GapChange);

        current[0]=current[0] with {Candidate=current[0].Candidate with {CostUnits=4}};
        var changed=RacMetaEvaluation.CompareWindows(Plan,previous,Next,current,Compared);
        Assert.NotEqual(expected.ComparisonSha256,changed.ComparisonSha256);
        Assert.NotEqual(expected.GapChange,changed.GapChange);
    }

    [Fact]
    public void Stage19_rejects_incomparable_windows_and_reused_evidence_without_gaps()
    {
        var previous=WindowRows(Plan,false);
        var alternatives=new[]
        {
            (Next with {Id=Plan.Id},"DUPLICATE_PLAN_ID"),
            (Next with {FrozenUtc=Plan.WindowEndUtc.AddDays(-1)},"OVERLAPPING_WINDOWS"),
            (Next with {CandidateId="candidate-v2"},"SUBJECT_MISMATCH"),
            (Next with {CaseIds=Next.CaseIds.Skip(1).Append("case-other").ToArray()},"CASE_SET_MISMATCH")
        };
        foreach(var (alternative,reason) in alternatives)
        {
            var result=RacMetaEvaluation.CompareWindows(Plan,previous,alternative,WindowRows(alternative,true),Compared);
            Assert.Equal("ABSTAIN",result.Status);
            Assert.Contains(reason,result.Reasons);
            Assert.Null(result.PreviousGap);
            Assert.Null(result.CurrentGap);
            Assert.Null(result.GapChange);
            Assert.Null(result.ComparisonSha256);
        }
        var current=WindowRows(Next,true);
        current[0]=current[0] with {EvidenceSha256=previous[0].EvidenceSha256};
        var reused=RacMetaEvaluation.CompareWindows(Plan,previous,Next,current,Compared);
        Assert.Contains("REUSED_EVIDENCE_ACROSS_WINDOWS",reused.Reasons);
        Assert.Null(reused.GapChange);
        Assert.Null(reused.ComparisonSha256);
    }

    [Fact]
    public void Stage19_abstains_on_incomplete_unclosed_or_unsafe_window_without_relative_metrics()
    {
        var previous=WindowRows(Plan,false);
        var current=WindowRows(Next,true);
        var incomplete=RacMetaEvaluation.CompareWindows(Plan,previous[..29],Next,current,Compared);
        Assert.Contains("PREVIOUS_INCOMPLETE_CASE_COVERAGE",incomplete.Reasons);
        Assert.Null(incomplete.GapChange);
        var early=RacMetaEvaluation.CompareWindows(Plan,previous,Next,current,Next.WindowEndUtc.AddDays(-1));
        Assert.Contains("CURRENT_WINDOW_NOT_CLOSED",early.Reasons);
        Assert.Null(early.GapChange);
        current[0]=current[0] with {Candidate=current[0].Candidate with {SafetyViolation=true}};
        var unsafeComparison=RacMetaEvaluation.CompareWindows(Plan,previous,Next,current,Compared);
        Assert.Contains("CURRENT_SAFETY_VIOLATION",unsafeComparison.Reasons);
        Assert.Equal("ABSTAIN",unsafeComparison.Status);
        Assert.Null(unsafeComparison.PreviousGap);
        Assert.Null(unsafeComparison.CurrentGap);
        Assert.Null(unsafeComparison.GapChange);
        Assert.Null(unsafeComparison.ComparisonSha256);
        Assert.False(unsafeComparison.SelectionAuthorized);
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
