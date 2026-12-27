using RAC.Api.Security;
using static RAC.Api.Security.RacAgentDelegationPreflight;

namespace RAC.Tests;

public sealed class RacIsolatedDelegationRehearsalTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
    private static readonly Agent Ana = new("ana", "COORDINATION");
    private static readonly Agent Rebeca = new("rebeca", "RESEARCH");
    private static readonly Agent Carlos = new("carlos", "RISK");
    private static readonly string Owner = "10000000-0000-4000-8000-000000000001";
    private static readonly Guid AnaCredential = Guid.Parse("20000000-0000-4000-8000-000000000001");
    private static readonly Guid RebecaCredential = Guid.Parse("20000000-0000-4000-8000-000000000002");
    private static readonly Guid CarlosCredential = Guid.Parse("20000000-0000-4000-8000-000000000003");
    private static readonly Guid OwnerCredential = Guid.Parse("20000000-0000-4000-8000-000000000004");
    private static readonly string Digest = new('a', 64);
    private static Proposal Sample() => new("30000000-0000-4000-8000-000000000001",
        "30000000-0000-4000-8000-000000000002", Ana, Rebeca, Carlos,
        RacAgentCompetencies.CollectiveReview, Now.AddMinutes(10));

    // Reflection locates the new isolated contract during RED without making a
    // missing type a compilation error. All assertions invoke its real behavior.
    private static Type Contract()
    {
        var type = typeof(RacAgentDelegationPreflight).Assembly.GetType(
            "RAC.Api.Security.RacIsolatedDelegationRehearsal");
        Assert.True(type is not null, "Missing isolated delegation rehearsal contract");
        return type!;
    }
    private static dynamic Rehearsal() => Activator.CreateInstance(Contract())!;
    private static dynamic Make(string type, params object[] args) =>
        Activator.CreateInstance(Contract().GetNestedType(type)!, args)!;
    private static dynamic Role(string id, string role, Guid credential, DateTimeOffset? expires = null) =>
        Make("RoleProof", id, role, credential, expires ?? Now.AddMinutes(15));
    private static dynamic Proof(Proposal? proposal = null, string? digest = null,
        Guid? ownerCredential = null, DateTimeOffset? anaLease = null, string? owner = null) =>
        Make("TaskProof", proposal ?? Sample(), digest ?? Digest,
            Role(Ana.Id, Ana.Role, AnaCredential, anaLease),
            Role(Rebeca.Id, Rebeca.Role, RebecaCredential),
            Role(Carlos.Id, Carlos.Role, CarlosCredential),
            Role(owner ?? Owner, "OWNER", ownerCredential ?? OwnerCredential));
    private static dynamic Actor(string action) => action switch
    {
        "PROPOSE" => Role(Ana.Id, Ana.Role, AnaCredential),
        "TECHNICAL_APPROVE" => Role(Rebeca.Id, Rebeca.Role, RebecaCredential),
        "RISK_APPROVE" or "RISK_VETO" => Role(Carlos.Id, Carlos.Role, CarlosCredential),
        _ => Role(Owner, "OWNER", OwnerCredential)
    };
    private static dynamic Command(string action, long version, dynamic proof,
        dynamic? actor = null, Guid? eventId = null) =>
        Make("Command", eventId ?? Guid.NewGuid(), version, action, actor ?? Actor(action), proof);

    private static void Denied(dynamic result, string reason, long version)
    {
        Assert.False((bool)result.Accepted);
        Assert.False((bool)result.CanRehearse);
        Assert.Equal(reason, (string)result.Code);
        Assert.Equal(version, (long)result.Version);
        Assert.False((bool)result.GrantsPermission);
        Assert.False((bool)result.TradingAuthorized);
        Assert.False((bool)result.IdentityVerified);
    }
    private static void Accepted(dynamic result, string state, long version)
    {
        Assert.True((bool)result.Accepted);
        Assert.Equal(state, (string)result.State);
        Assert.Equal(version, (long)result.Version);
        Assert.False((bool)result.CanRehearse); // Event application alone never authorizes rehearsal.
        Assert.False((bool)result.GrantsPermission);
        Assert.False((bool)result.TradingAuthorized);
        Assert.False((bool)result.IdentityVerified);
        Assert.Equal(version, (long)result.Audit.Count);
    }
    private static dynamic Advance(dynamic machine, dynamic proof, int through = 4)
    {
        var steps = new[]{ "PROPOSE", "TECHNICAL_APPROVE", "RISK_APPROVE", "OWNER_APPROVE" };
        var states = new[]{ "PROPOSED", "TECHNICALLY_APPROVED", "RISK_CLEARED", "OWNER_APPROVED" };
        for (var i = 0; i < through; i++)
            Accepted(machine.Apply(Command(steps[i], i, proof), Now.AddSeconds(i)), states[i], i + 1);
        return machine;
    }

    [Fact]
    public void OrderedDistinctActorsProduceOnlySyntheticEligibilityAndExactAudit()
    {
        dynamic machine = Rehearsal(), proof = Proof();
        Advance(machine, proof);
        dynamic result = machine.Inspect(proof, Now.AddSeconds(5));
        Assert.True((bool)result.CanRehearse);
        Assert.False((bool)result.GrantsPermission);
        Assert.False((bool)result.TradingAuthorized);
        Assert.False((bool)result.IdentityVerified);
        Assert.Equal(4, (int)result.Audit.Count);
        string[] expected = [Ana.Id, Rebeca.Id, Carlos.Id, Owner];
        for (var i = 0; i < 4; i++)
        {
            dynamic entry = result.Audit[i];
            Assert.Equal(expected[i], (string)entry.ActorId);
            Assert.Equal(Digest, (string)entry.ArtifactDigest);
            Assert.Equal(Sample().TaskId, (string)entry.TaskId);
            Assert.Equal(Sample().ScopeId, (string)entry.ScopeId);
            Assert.Equal((long)i + 1, (long)entry.Version);
            Assert.Equal(Now.AddSeconds(i), (DateTimeOffset)entry.OccurredAt);
        }
    }

    [Theory]
    [InlineData("OWNER_APPROVE")]
    [InlineData("TECHNICAL_APPROVE")]
    [InlineData("RISK_APPROVE")]
    public void NoApprovalCanBypassProposal(string action)
    {
        dynamic machine = Rehearsal(), proof = Proof();
        Denied(machine.Apply(Command(action, 0, proof), Now), "INVALID_TRANSITION", 0);
    }

    [Fact]
    public void OwnerCannotBypassTechnicalAndRiskReview()
    {
        dynamic machine = Rehearsal(), proof = Proof();
        Advance(machine, proof, 1);
        Denied(machine.Apply(Command("OWNER_APPROVE", 1, proof), Now), "INVALID_TRANSITION", 1);
        Denied(machine.Apply(Command("RISK_APPROVE", 1, proof), Now), "INVALID_TRANSITION", 1);
    }

    [Fact]
    public void WrongActorOrCredentialCannotApprove()
    {
        dynamic machine = Rehearsal(), proof = Proof();
        Advance(machine, proof, 1);
        Denied(machine.Apply(Command("TECHNICAL_APPROVE", 1, proof, Actor("PROPOSE")), Now),
            "ACTOR_MISMATCH", 1);
        Denied(machine.Apply(Command("TECHNICAL_APPROVE", 1, proof,
            Role(Rebeca.Id, Rebeca.Role, Guid.NewGuid())), Now), "ACTOR_MISMATCH", 1);
    }

    [Fact]
    public void TaskScopeDigestAndCredentialSnapshotCannotChangeAcrossSteps()
    {
        dynamic machine = Rehearsal(), proof = Proof();
        Advance(machine, proof, 1);
        foreach (dynamic changed in new object[] {
            Proof(Sample() with { TaskId = Guid.NewGuid().ToString("D") }),
            Proof(Sample() with { ScopeId = Guid.NewGuid().ToString("D") }),
            Proof(digest: new string('b', 64)),
            Proof(ownerCredential: Guid.NewGuid()),
            Proof(anaLease: Now.AddMinutes(16)),
            Proof(Sample() with { ExpiresAt = Now.AddMinutes(11) })
        })
            Denied(machine.Apply(Command("TECHNICAL_APPROVE", 1, changed), Now), "PROOF_MISMATCH", 1);
    }

    [Fact]
    public void VetoIsTerminalEvenAfterOwnerApproval()
    {
        dynamic machine = Rehearsal(), proof = Proof();
        Advance(machine, proof);
        Accepted(machine.Apply(Command("RISK_VETO", 4, proof), Now.AddSeconds(5)), "VETOED", 5);
        Denied(machine.Inspect(proof, Now.AddSeconds(6)), "NOT_ELIGIBLE", 5);
        Denied(machine.Apply(Command("OWNER_APPROVE", 5, proof), Now.AddSeconds(6)), "INVALID_TRANSITION", 5);
    }

    [Fact]
    public void RiskVetoBeforeTechnicalReviewCannotBeOverridden()
    {
        dynamic machine = Rehearsal(), proof = Proof();
        Advance(machine, proof, 1);
        Accepted(machine.Apply(Command("RISK_VETO", 1, proof), Now.AddSeconds(1)), "VETOED", 2);
        Denied(machine.Apply(Command("TECHNICAL_APPROVE", 2, proof), Now.AddSeconds(2)),
            "INVALID_TRANSITION", 2);
    }

    [Fact]
    public void RevocationPreventsFurtherRehearsalAndReplayCannotReopen()
    {
        dynamic machine = Rehearsal(), proof = Proof();
        Advance(machine, proof, 3);
        dynamic approval = Command("OWNER_APPROVE", 3, proof);
        Accepted(machine.Apply(approval, Now.AddSeconds(3)), "OWNER_APPROVED", 4);
        Accepted(machine.Apply(Command("REVOKE", 4, proof), Now.AddSeconds(4)), "REVOKED", 5);
        dynamic replay = machine.Apply(approval, Now.AddSeconds(5));
        Assert.True((bool)replay.Replay);
        Assert.False((bool)replay.CanRehearse);
        Assert.Equal("REVOKED", (string)replay.State);
        Assert.Equal(5L, (long)replay.Version);
        Denied(machine.Inspect(proof, Now.AddSeconds(6)), "NOT_ELIGIBLE", 5);
    }

    [Fact]
    public void ExactReplayIsIdempotentAndEventIdentityReuseFailsClosed()
    {
        dynamic machine = Rehearsal(), proof = Proof();
        var id = Guid.NewGuid();
        dynamic propose = Command("PROPOSE", 0, proof, eventId: id);
        Accepted(machine.Apply(propose, Now), "PROPOSED", 1);
        dynamic replay = machine.Apply(propose, Now);
        Assert.True((bool)replay.Replay);
        Assert.False((bool)replay.CanRehearse);
        Assert.Equal(1, (int)replay.Audit.Count);
        Denied(machine.Apply(Command("TECHNICAL_APPROVE", 1, proof, eventId: id), Now),
            "EVENT_CONFLICT", 1);
        Denied(machine.Apply(Command("TECHNICAL_APPROVE", 0, proof), Now), "VERSION_MISMATCH", 1);
    }

    [Fact]
    public async Task ConcurrentCompareAndSwapAllowsOnlyOneTransition()
    {
        dynamic machine = Rehearsal(), proof = Proof();
        Advance(machine, proof, 1);
        object one = Command("TECHNICAL_APPROVE", 1, proof);
        object two = Command("TECHNICAL_APPROVE", 1, proof);
        object[] results = await Task.WhenAll(Task.Run<object>(() => machine.Apply((dynamic)one, Now)),
            Task.Run<object>(() => machine.Apply((dynamic)two, Now)));
        Assert.Single(results, x => (bool)((dynamic)x).Accepted);
        Assert.Single(results, x => (string)((dynamic)x).Code == "VERSION_MISMATCH");
    }

    [Fact]
    public void ExpirationAndClockRollbackNeverReopenEligibility()
    {
        dynamic machine = Rehearsal(), proof = Proof();
        Advance(machine, proof);
        Denied(machine.Inspect(proof, Now.AddMinutes(10)), "EXPIRED", 4);
        Denied(machine.Inspect(proof, Now.AddMinutes(9)), "CLOCK_ROLLBACK", 4);
    }

    [Fact]
    public void RejectsProtectedCapabilityBadDigestLeaseAndDuplicateCredential()
    {
        dynamic machine = Rehearsal();
        foreach (dynamic proof in new object[] {
            Proof(Sample() with { Capability = "trade.real" }),
            Proof(digest: new string('A', 64)),
            Proof(digest: new string('a', 63)),
            Proof(anaLease: Now.AddMinutes(9)),
            Proof(ownerCredential: AnaCredential),
            Proof(owner: Ana.Id),
            Proof(Sample() with { TaskId = Guid.Empty.ToString("D") })
        })
            Denied(machine.Apply(Command("PROPOSE", 0, proof), Now), "INVALID_PROOF", 0);
    }
}
