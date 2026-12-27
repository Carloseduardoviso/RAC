using RAC.Application;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacSyntheticWarningOutcomeAuditTests
{
    private static readonly DateTimeOffset Declared=new(2026,12,22,0,0,0,TimeSpan.Zero);
    private static readonly DateTimeOffset Evaluated=Declared.AddDays(2);
    private static string Hash(char c)=>new(c,64);

    private static RacSyntheticWarningOutcomeAudit.Protocol Protocol(
        RacSyntheticWarningOutcomeAudit.BaselineKind baseline=RacSyntheticWarningOutcomeAudit.BaselineKind.NeverAlert)
        =>new("synthetic-study-a","SYNTHETIC_METHOD_ONLY",Declared,baseline,
            Enumerable.Range(0,5).Select(i=>new RacSyntheticWarningOutcomeAudit.CaseWindow(
                "synthetic-case-"+i,Declared.AddDays(1).AddHours(i*2),Declared.AddDays(1).AddHours(i*2+1))).ToArray());

    private static RacSyntheticWarningOutcomeAudit.Observation[] Rows(RacSyntheticWarningOutcomeAudit.ProtocolReceipt receipt)
    {
        var windows=receipt.Protocol.Cases;
        var result=new RacSyntheticWarningOutcomeAudit.Observation[windows.Count];
        // Event at minute 40/20/30 in cases 0/2/4; case 4 alert available exactly at event.
        for(int i=0;i<windows.Count;i++)
        {
            var w=windows[i];
            DateTimeOffset? issued=i is 0 or 1 or 4 ? w.StartUtc.AddMinutes(5):null;
            DateTimeOffset? available=i is 0 or 1 ? w.StartUtc.AddMinutes(10):
                i==4 ? w.StartUtc.AddMinutes(30):null;
            DateTimeOffset? outcome=i==0 ? w.StartUtc.AddMinutes(40):
                i==2 ? w.StartUtc.AddMinutes(20):i==4 ? w.StartUtc.AddMinutes(30):null;
            result[i]=new(w.CaseId,receipt.ProtocolSha256,issued,available,w.EndUtc,
                outcome,w.EndUtc.AddMinutes(1),Hash((char)('1'+i)),Hash((char)('A'+i)));
        }
        return result;
    }

    [Fact]
    public void Manual_matrix_uses_availability_not_issue_for_timeliness_and_fixed_never_alert_baseline()
    {
        var p=RacSyntheticWarningOutcomeAudit.Seal(Protocol());
        var output=RacSyntheticWarningOutcomeAudit.Evaluate(p,Rows(p),Evaluated);
        Assert.Equal("SYNTHETIC_WARNING_DIAGNOSTIC_ONLY",output.Status);
        Assert.Empty(output.Reasons);
        Assert.NotNull(output.EvidenceSha256);
        var c=Assert.IsType<RacSyntheticWarningOutcomeAudit.Metrics>(output.Candidate);
        Assert.Equal(5,c.Cases);
        Assert.Equal(1,c.TruePositives);
        Assert.Equal(1,c.FalsePositives);
        Assert.Equal(2,c.FalseNegatives);
        Assert.Equal(1,c.TrueNegatives);
        Assert.Equal(1,c.LateAlerts);
        Assert.Equal(0.5m,c.FalsePositiveRate);
        Assert.Equal(2m/3m,c.FalseNegativeRate);
        Assert.Equal(1800m,c.MeanTimelyLeadSeconds);
        var b=Assert.IsType<RacSyntheticWarningOutcomeAudit.Metrics>(output.Baseline);
        Assert.Equal(5,b.Cases);
        Assert.Equal(0,b.TruePositives);
        Assert.Equal(0,b.FalsePositives);
        Assert.Equal(3,b.FalseNegatives);
        Assert.Equal(2,b.TrueNegatives);
        Assert.Equal(0,b.LateAlerts);
        Assert.Equal(0m,b.FalsePositiveRate);
        Assert.Equal(1m,b.FalseNegativeRate);
        Assert.Null(b.MeanTimelyLeadSeconds);
        AssertNoAuthority(output);
    }

    [Fact]
    public void Predeclared_always_alert_at_window_start_baseline_uses_exact_same_outcomes()
    {
        var p=RacSyntheticWarningOutcomeAudit.Seal(Protocol(RacSyntheticWarningOutcomeAudit.BaselineKind.AlwaysAlertAtWindowStart));
        var output=RacSyntheticWarningOutcomeAudit.Evaluate(p,Rows(p),Evaluated);
        var c=Assert.IsType<RacSyntheticWarningOutcomeAudit.Metrics>(output.Candidate);
        var b=Assert.IsType<RacSyntheticWarningOutcomeAudit.Metrics>(output.Baseline);
        Assert.Equal(c.Cases,b.Cases);
        Assert.Equal(3,b.TruePositives);
        Assert.Equal(2,b.FalsePositives);
        Assert.Equal(0,b.FalseNegatives);
        Assert.Equal(0,b.TrueNegatives);
        Assert.Equal(1m,b.FalsePositiveRate);
        Assert.Equal(0m,b.FalseNegativeRate);
        Assert.Equal(1800m,b.MeanTimelyLeadSeconds);
        AssertNoAuthority(output);
    }

    [Fact]
    public void Missing_positive_or_negative_denominator_is_null_not_zero()
    {
        var p=RacSyntheticWarningOutcomeAudit.Seal(Protocol());
        var rows=Rows(p).Select(x=>x with {AlertIssuedUtc=null,AlertAvailableUtc=null,OutcomeOccurredUtc=null}).ToArray();
        var output=RacSyntheticWarningOutcomeAudit.Evaluate(p,rows,Evaluated);
        Assert.Equal(0m,output.Candidate!.FalsePositiveRate);
        Assert.Null(output.Candidate.FalseNegativeRate);
        Assert.Null(output.Baseline!.FalseNegativeRate);
        Assert.Null(output.Candidate.MeanTimelyLeadSeconds);

        rows=rows.Select((x,i)=>x with {OutcomeOccurredUtc=p.Protocol.Cases[i].StartUtc.AddMinutes(30)}).ToArray();
        output=RacSyntheticWarningOutcomeAudit.Evaluate(p,rows,Evaluated);
        Assert.Null(output.Candidate!.FalsePositiveRate);
        Assert.Null(output.Baseline!.FalsePositiveRate);
        Assert.Equal(1m,output.Candidate.FalseNegativeRate);
        AssertNoAuthority(output);
    }

    [Fact]
    public void Omitted_unknown_duplicate_or_conflicting_case_suppresses_both_metrics()
    {
        var p=RacSyntheticWarningOutcomeAudit.Seal(Protocol());
        var rows=Rows(p);
        AssertBlocked(RacSyntheticWarningOutcomeAudit.Evaluate(p,rows[..^1],Evaluated),"CASE_COVERAGE_INVALID");
        AssertBlocked(RacSyntheticWarningOutcomeAudit.Evaluate(p,[..rows,rows[0]],Evaluated),"CASE_COVERAGE_INVALID");
        AssertBlocked(RacSyntheticWarningOutcomeAudit.Evaluate(p,[..rows,rows[0] with {OutcomeOccurredUtc=null}],Evaluated),
            "CASE_COVERAGE_INVALID");
        rows[4]=rows[4] with {CaseId="synthetic-case-foreign"};
        AssertBlocked(RacSyntheticWarningOutcomeAudit.Evaluate(p,rows,Evaluated),"CASE_COVERAGE_INVALID");
    }

    [Fact]
    public void Partial_future_or_out_of_window_receipt_is_not_guessed_absence()
    {
        var p=RacSyntheticWarningOutcomeAudit.Seal(Protocol());
        var rows=Rows(p);
        var w=p.Protocol.Cases[0];
        var original=rows[0];
        var bad=new[]
        {
            original with {AlertIssuedUtc=original.AlertAvailableUtc!.Value.AddTicks(1)},
            original with {AlertAvailableUtc=null},
            original with {AlertIssuedUtc=w.StartUtc.AddTicks(-1)},
            original with {AlertAvailableUtc=w.EndUtc},
            original with {OutcomeOccurredUtc=w.StartUtc},
            original with {OutcomeOccurredUtc=w.EndUtc.AddTicks(1)},
            original with {OutcomeAvailableUtc=w.EndUtc.AddTicks(-1)},
            original with {OutcomeAvailableUtc=Evaluated.AddTicks(1)},
            original with {WindowClosedUtc=w.EndUtc.AddTicks(-1)},
            original with {WindowClosedUtc=Evaluated.AddTicks(1)}
        };
        foreach(var row in bad)
        {
            rows[0]=row;
            AssertBlocked(RacSyntheticWarningOutcomeAudit.Evaluate(p,rows,Evaluated),"CASE_CHRONOLOGY_INVALID");
        }
    }

    [Fact]
    public void Protocol_must_predeclare_unique_disjoint_windows_and_supported_baseline()
    {
        var p=Protocol();
        var cases=p.Cases.ToArray();
        cases[1]=cases[1] with {StartUtc=cases[0].StartUtc.AddMinutes(1)};
        Assert.Throws<ArgumentException>(()=>RacSyntheticWarningOutcomeAudit.Seal(p with {Cases=cases}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticWarningOutcomeAudit.Seal(p with {DeclaredUtc=p.Cases[0].StartUtc}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticWarningOutcomeAudit.Seal(p with {Cases=[p.Cases[0],p.Cases[0]]}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticWarningOutcomeAudit.Seal(p with {Baseline=(RacSyntheticWarningOutcomeAudit.BaselineKind)99}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticWarningOutcomeAudit.Seal(p with {Mode="REAL"}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticWarningOutcomeAudit.Seal(p with {StudyId="actual-study"}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticWarningOutcomeAudit.Seal(p with
            {Cases=Enumerable.Repeat(p.Cases[0],1001).ToArray()}));
        var receipt=RacSyntheticWarningOutcomeAudit.Seal(p);
        AssertBlocked(RacSyntheticWarningOutcomeAudit.Evaluate(receipt with {ProtocolSha256=Hash('F')},Rows(receipt),Evaluated),
            "INVALID_SYNTHETIC_PROTOCOL");
    }

    [Fact]
    public void Canonical_utc_order_and_protocol_binding_reproduce_only_aggregate_digest()
    {
        var p=RacSyntheticWarningOutcomeAudit.Seal(Protocol());
        var rows=Rows(p);
        var expected=RacSyntheticWarningOutcomeAudit.Evaluate(p,rows,Evaluated);
        var offset=TimeSpan.FromHours(-4);
        var reordered=RacSyntheticWarningOutcomeAudit.Seal(p.Protocol with
        {
            DeclaredUtc=p.Protocol.DeclaredUtc.ToOffset(offset),
            Cases=p.Protocol.Cases.Reverse().Select(w=>w with
                {StartUtc=w.StartUtc.ToOffset(offset),EndUtc=w.EndUtc.ToOffset(offset)}).ToArray()
        });
        Assert.Equal(p.ProtocolSha256,reordered.ProtocolSha256);
        var permuted=rows.Reverse().Select(row=>row with
        {
            AlertIssuedUtc=row.AlertIssuedUtc?.ToOffset(offset),AlertAvailableUtc=row.AlertAvailableUtc?.ToOffset(offset),
            WindowClosedUtc=row.WindowClosedUtc.ToOffset(offset),OutcomeOccurredUtc=row.OutcomeOccurredUtc?.ToOffset(offset),
            OutcomeAvailableUtc=row.OutcomeAvailableUtc.ToOffset(offset)
        }).ToArray();
        var actual=RacSyntheticWarningOutcomeAudit.Evaluate(reordered,permuted,Evaluated.ToOffset(offset));
        Assert.Equal(expected.EvidenceSha256,actual.EvidenceSha256);
        var json=JsonSerializer.Serialize(actual);
        Assert.DoesNotContain("synthetic-case-0",json);
        Assert.DoesNotContain(Hash('A'),json);
        rows[0]=rows[0] with {ProtocolSha256=Hash('F')};
        AssertBlocked(RacSyntheticWarningOutcomeAudit.Evaluate(p,rows,Evaluated),"INVALID_CASE_EVIDENCE");
    }

    [Fact]
    public void Malformed_or_reused_evidence_and_unbounded_population_fail_closed()
    {
        var p=RacSyntheticWarningOutcomeAudit.Seal(Protocol());
        var rows=Rows(p);
        AssertBlocked(RacSyntheticWarningOutcomeAudit.Evaluate(p,Enumerable.Repeat(rows[0],1001).ToArray(),Evaluated),
            "CASE_COVERAGE_INVALID");
        var a=rows[0];
        rows[0]=a with {AlertEvidenceSha256=Hash('0')};
        AssertBlocked(RacSyntheticWarningOutcomeAudit.Evaluate(p,rows,Evaluated),"INVALID_CASE_EVIDENCE");
        rows[0]=a with {OutcomeEvidenceSha256=a.AlertEvidenceSha256};
        AssertBlocked(RacSyntheticWarningOutcomeAudit.Evaluate(p,rows,Evaluated),"REUSED_CASE_EVIDENCE");
        rows[0]=a;
        rows[1]=rows[1] with {OutcomeEvidenceSha256=a.OutcomeEvidenceSha256};
        AssertBlocked(RacSyntheticWarningOutcomeAudit.Evaluate(p,rows,Evaluated),"REUSED_CASE_EVIDENCE");
    }

    private static void AssertBlocked(RacSyntheticWarningOutcomeAudit.Assessment output,string reason)
    {
        Assert.Equal("SYNTHETIC_WARNING_DIAGNOSTIC_BLOCKED",output.Status);
        Assert.Contains(reason,output.Reasons);
        Assert.Null(output.Candidate);
        Assert.Null(output.Baseline);
        Assert.Null(output.EvidenceSha256);
        AssertNoAuthority(output);
    }

    private static void AssertNoAuthority(RacSyntheticWarningOutcomeAudit.Assessment output)
    {
        Assert.False(output.ForecastAuthorized);
        Assert.False(output.NotificationAuthorized);
        Assert.False(output.ModelPromotionAuthorized);
        Assert.False(output.IndependentEvidenceAuthenticated);
        Assert.False(output.ActionAuthorized);
        Assert.False(output.TradingAuthorized);
    }
}
