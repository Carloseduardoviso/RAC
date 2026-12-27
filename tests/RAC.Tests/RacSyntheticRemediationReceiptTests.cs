using RAC.Application;

namespace RAC.Tests;

public sealed class RacSyntheticRemediationReceiptTests
{
    private static readonly DateTimeOffset Declared=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static string Hash(char c)=>new(c,64);
    private static RacSyntheticRemediationReceipt.Plan Plan(
        RacSyntheticRemediationReceipt.FixtureKind kind=RacSyntheticRemediationReceipt.FixtureKind.RestoreFixtureState)
        =>new("fixture-primary","fixture-action-a",kind,Declared,Declared.AddHours(2),
            TimeSpan.FromMinutes(30),Declared.AddMinutes(1),Hash('1'),Hash('2'),false,Declared.AddHours(-1),
            Hash('A'),Hash('B'),Hash('A'),"fixture-unaffected",Hash('C'));

    private static RacSyntheticRemediationReceipt.Transcript Transcript(RacSyntheticRemediationReceipt.PlanReceipt receipt)
        =>new("fixture-attempt-a",receipt.PlanSha256,receipt.Plan.FixtureId,receipt.Plan.ActionId,receipt.Plan.Kind,
            Declared.AddMinutes(5),Declared.AddMinutes(10),Hash('A'),Hash('B'),Hash('B'),Hash('A'),
            "fixture-unaffected",Hash('C'),Hash('C'),false);

    [Fact]
    public void Complete_inert_fixture_transcript_reports_documentary_consistency_only()
    {
        foreach(var kind in new[]{RacSyntheticRemediationReceipt.FixtureKind.RestoreFixtureState,
            RacSyntheticRemediationReceipt.FixtureKind.RevertFixtureConfiguration})
        {
            var receipt=RacSyntheticRemediationReceipt.Seal(Plan(kind));
            var result=RacSyntheticRemediationReceipt.Inspect(receipt,Transcript(receipt));
            Assert.Equal("DECLARED_FIXTURE_REHEARSAL_ONLY",result.Status);
            Assert.Empty(result.Reasons);
            Assert.Equal(receipt.PlanSha256,result.PlanSha256);
            Assert.NotNull(result.EvidenceSha256);
            AssertNoAuthority(result);
        }
    }

    [Fact]
    public void Unknown_kind_nonsynthetic_scope_or_nonreversible_plan_is_invalid()
    {
        var plan=Plan();
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with
            {Kind=(RacSyntheticRemediationReceipt.FixtureKind)99}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with {FixtureId="host-service-a"}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with {FixtureId="fixture-"}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with {UnaffectedFixtureId=plan.FixtureId}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with {ProposedSha256=plan.BeforeSha256}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with {RollbackSha256=Hash('F')}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with {ApprovalEvidenceSha256="missing"}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with {HistoryEvidenceSha256="missing"}));
    }

    [Fact]
    public void Transcript_must_bind_exact_plan_action_fixture_and_attempt_identity()
    {
        var receipt=RacSyntheticRemediationReceipt.Seal(Plan());
        var t=Transcript(receipt);
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {PlanSha256=Hash('F')}),"TRANSCRIPT_BINDING_INVALID");
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {FixtureId="fixture-other"}),"TRANSCRIPT_BINDING_INVALID");
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {ActionId="fixture-action-b"}),"TRANSCRIPT_BINDING_INVALID");
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with
            {Kind=RacSyntheticRemediationReceipt.FixtureKind.RevertFixtureConfiguration}),"TRANSCRIPT_BINDING_INVALID");
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {AttemptId="actual-attempt"}),"TRANSCRIPT_BINDING_INVALID");
    }

    [Fact]
    public void Declared_approval_window_and_cooldown_are_checked_without_authorizing_action()
    {
        var receipt=RacSyntheticRemediationReceipt.Seal(Plan());
        var t=Transcript(receipt);
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {StartedUtc=Declared}),
            "TRANSCRIPT_CHRONOLOGY_INVALID");
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {CompletedUtc=receipt.Plan.ExpiresUtc.AddTicks(1)}),
            "TRANSCRIPT_CHRONOLOGY_INVALID");
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {CompletedUtc=t.StartedUtc}),
            "TRANSCRIPT_CHRONOLOGY_INVALID");

        var recent=RacSyntheticRemediationReceipt.Seal(Plan() with {PriorAttemptCompletedUtc=Declared.AddMinutes(-5)});
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(recent,Transcript(recent)),"DECLARED_COOLDOWN_NOT_MET");
        var exact=RacSyntheticRemediationReceipt.Seal(Plan() with {PriorAttemptCompletedUtc=Declared.AddMinutes(-25)});
        var atBoundary=RacSyntheticRemediationReceipt.Inspect(exact,Transcript(exact));
        Assert.Equal("DECLARED_FIXTURE_REHEARSAL_ONLY",atBoundary.Status);
        AssertNoAuthority(atBoundary);
    }

    [Fact]
    public void Before_proposed_replay_and_rollback_fingerprints_must_match_exact_declarations()
    {
        var receipt=RacSyntheticRemediationReceipt.Seal(Plan());
        var t=Transcript(receipt);
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {BeforeSha256=Hash('F')}),"FIXTURE_STATE_MISMATCH");
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {ProposedSha256=t.BeforeSha256}),"FIXTURE_STATE_MISMATCH");
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {ReplayedSha256=Hash('F')}),"FIXTURE_STATE_MISMATCH");
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {RolledBackSha256=t.ProposedSha256}),"FIXTURE_STATE_MISMATCH");
    }

    [Fact]
    public void Unaffected_scope_or_unknown_outside_effects_blocks_documentary_consistency()
    {
        var receipt=RacSyntheticRemediationReceipt.Seal(Plan());
        var t=Transcript(receipt);
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {UnaffectedFixtureId="fixture-other"}),"FIXTURE_ISOLATION_MISMATCH");
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {UnaffectedBeforeSha256=Hash('F')}),"FIXTURE_ISOLATION_MISMATCH");
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {UnaffectedAfterSha256=Hash('F')}),"FIXTURE_ISOLATION_MISMATCH");
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {OutsideEffectsObserved=true}),"FIXTURE_ISOLATION_MISMATCH");
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt,t with {OutsideEffectsObserved=null}),"FIXTURE_ISOLATION_MISMATCH");
    }

    [Fact]
    public void Canonical_utc_repeated_transcript_and_exact_digest_binding_do_not_assert_real_idempotence()
    {
        var plan=Plan();
        var receipt=RacSyntheticRemediationReceipt.Seal(plan);
        var t=Transcript(receipt);
        var expected=RacSyntheticRemediationReceipt.Inspect(receipt,t);
        var offset=TimeSpan.FromHours(-4);
        var sameReceipt=RacSyntheticRemediationReceipt.Seal(plan with
        {
            DeclaredUtc=plan.DeclaredUtc.ToOffset(offset),ExpiresUtc=plan.ExpiresUtc.ToOffset(offset),
            ApprovalDeclaredUtc=plan.ApprovalDeclaredUtc.ToOffset(offset),
            PriorAttemptCompletedUtc=plan.PriorAttemptCompletedUtc!.Value.ToOffset(offset)
        });
        Assert.Equal(receipt.PlanSha256,sameReceipt.PlanSha256);
        var actual=RacSyntheticRemediationReceipt.Inspect(sameReceipt,t with
            {StartedUtc=t.StartedUtc.ToOffset(offset),CompletedUtc=t.CompletedUtc.ToOffset(offset)});
        Assert.Equal(expected.EvidenceSha256,actual.EvidenceSha256);
        Assert.Equal(expected.EvidenceSha256,RacSyntheticRemediationReceipt.Inspect(receipt,t).EvidenceSha256);
        Assert.NotEqual(expected.EvidenceSha256,
            RacSyntheticRemediationReceipt.Inspect(receipt,t with {AttemptId="fixture-attempt-b"}).EvidenceSha256);
        AssertBlocked(RacSyntheticRemediationReceipt.Inspect(receipt with {PlanSha256=Hash('F')},t),"INVALID_PLAN_RECEIPT");
        AssertNoAuthority(actual);
    }

    [Fact]
    public void Unknown_history_or_approval_chronology_cannot_satisfy_rehearsal_plan()
    {
        var plan=Plan();
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with {PriorAttemptCompletedUtc=null}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with {DeclaredNoPriorAttempt=true}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with {PriorAttemptCompletedUtc=Declared.AddTicks(1)}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with {ApprovalDeclaredUtc=Declared.AddTicks(-1)}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with {Cooldown=TimeSpan.Zero}));
        Assert.Throws<ArgumentException>(()=>RacSyntheticRemediationReceipt.Seal(plan with {ExpiresUtc=Declared}));
        var noPrior=RacSyntheticRemediationReceipt.Seal(plan with {DeclaredNoPriorAttempt=true,PriorAttemptCompletedUtc=null});
        var result=RacSyntheticRemediationReceipt.Inspect(noPrior,Transcript(noPrior));
        Assert.Equal("DECLARED_FIXTURE_REHEARSAL_ONLY",result.Status);
        AssertNoAuthority(result);
    }

    private static void AssertBlocked(RacSyntheticRemediationReceipt.Assessment result,string reason)
    {
        Assert.Equal("DECLARED_FIXTURE_REHEARSAL_BLOCKED",result.Status);
        Assert.Contains(reason,result.Reasons);
        Assert.Null(result.EvidenceSha256);
        AssertNoAuthority(result);
    }

    private static void AssertNoAuthority(RacSyntheticRemediationReceipt.Assessment result)
    {
        Assert.False(result.ApprovalAuthenticated);
        Assert.False(result.OperationalRollbackVerified);
        Assert.False(result.OperationalIdempotenceVerified);
        Assert.False(result.OperationalIsolationVerified);
        Assert.False(result.ActionAuthorized);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.TradingAuthorized);
    }
}
