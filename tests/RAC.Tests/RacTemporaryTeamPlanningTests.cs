using RAC.Application;

namespace RAC.Tests;

public sealed class RacTemporaryTeamPlanningTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 14, 0, 0, TimeSpan.Zero);
    private static readonly string Objective = new('A', 64);
    private static RacTemporaryTeamPlanning.Request Request() => new(
        "study-1", "RESEARCH_ISOLATED", Objective, Now.AddHours(1), Now.AddDays(2), "miguel",
        [new("gabriel", "rebeca", 2), new("rafael", "carlos", 1)]);
    private static RacTemporaryTeamPlanning.Snapshot Snapshot() => new(
        Now.AddMinutes(-1), true, RacOrganization.All,
        [RacDepartmentPolicy.Create("research", "Research", ["QUANTITATIVE_RESEARCH", "MARKET_DISCOVERY"]),
         RacDepartmentPolicy.Create("capital", "Capital", ["CAPITAL_ANALYSIS", "LIQUIDITY_COST_ANALYSIS"]),
         RacDepartmentPolicy.Create("audit", "Audit", ["AUDIT"])],
        [new("gabriel", "research", "REGISTERED", 3, false),
         new("rafael", "capital", "REGISTERED", 2, false),
         new("miguel", "audit", "REGISTERED", 1, true)], []);
    private static RacTemporaryTeamPlanning.Result Evaluate(
        RacTemporaryTeamPlanning.Request? request = null, RacTemporaryTeamPlanning.Snapshot? snapshot = null)
        => RacTemporaryTeamPlanning.Evaluate(request ?? Request(), snapshot ?? Snapshot(), Now, TimeSpan.FromMinutes(5));

    [Fact]
    public void Cross_department_study_preserves_reporting_and_requires_independent_review()
    {
        var snapshot = Snapshot();
        var original = snapshot.Roster.ToArray();
        var result = Evaluate(snapshot: snapshot);
        Assert.True(result.ReadyForIndependentReview);
        Assert.Equal("DECLARED_TEAM_REVIEW_REQUIRED", result.Status);
        Assert.Empty(result.Conflicts);
        Assert.Equal(original, snapshot.Roster.ToArray());
        Assert.Equal(3, result.RequestedUnits);
        Assert.False(result.ReservationAuthorized);
        Assert.False(result.AccessAuthorized);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Overlapping_commitment_blocks_member_but_adjacent_intervals_do_not()
    {
        var request = Request();
        var snapshot = Snapshot();
        var collision = new RacTemporaryTeamPlanning.Commitment("prior", "gabriel",
            request.StartsUtc.AddHours(-1), request.StartsUtc.AddHours(1));
        Assert.Contains(Evaluate(request, snapshot with { Commitments = [collision] }).Conflicts,
            c => c.Code == "SCHEDULE_CONFLICT" && c.MemberId == "gabriel");
        Assert.True(Evaluate(request, snapshot with
        {
            Commitments = [collision with { EndsUtc = request.StartsUtc }]
        }).ReadyForIndependentReview);
        Assert.True(Evaluate(request, snapshot with
        {
            Commitments = [collision with { StartsUtc = request.EndsUtc, EndsUtc = request.EndsUtc.AddHours(1) }]
        }).ReadyForIndependentReview);
    }

    [Fact]
    public void Existing_team_id_cannot_be_reissued_by_a_new_proposal()
    {
        var request = Request();
        var snapshot = Snapshot() with
        {
            Commitments = [new(request.TeamId, "gabriel", Now.AddDays(-2), Now.AddDays(-1))]
        };
        Assert.Contains(Evaluate(request, snapshot).Conflicts, c => c.Code == "TEAM_ID_ALREADY_PRESENT");
        Assert.False(Evaluate(request, snapshot).ReadyForIndependentReview);
    }

    [Fact]
    public void Untrusted_or_incomplete_calendar_does_not_imply_availability()
    {
        var snapshot = Snapshot();
        foreach (var s in new[]
        {
            snapshot with { CalendarCompleteDeclared = false },
            snapshot with { ObservedUtc = Now.AddMinutes(-6) },
            snapshot with { ObservedUtc = Now.AddTicks(1) }
        })
        {
            var result = Evaluate(snapshot: s);
            Assert.False(result.ReadyForIndependentReview);
            Assert.Contains(result.Conflicts, c => c.Code == "FRESH_COMPLETE_CALENDAR_REQUIRED");
        }
    }

    [Fact]
    public void Critical_work_capacity_and_unregistered_members_are_protected()
    {
        var snapshot = Snapshot();
        var rows = snapshot.Availability.Select(a => a.MemberId switch
        {
            "gabriel" => a with { ProtectedDuty = true, AvailableUnits = 0 },
            "rafael" => a with { State = "PENDING_HOMOLOGATION" },
            _ => a
        }).ToArray();
        var result = Evaluate(snapshot: snapshot with { Availability = rows });
        Assert.Contains(result.Conflicts, c => c.Code == "PROTECTED_DUTY" && c.MemberId == "gabriel");
        Assert.Contains(result.Conflicts, c => c.Code == "INSUFFICIENT_DECLARED_CAPACITY" && c.MemberId == "gabriel");
        Assert.Contains(result.Conflicts, c => c.Code == "MEMBER_NOT_REGISTERED" && c.MemberId == "rafael");
        Assert.False(result.ReadyForIndependentReview);
    }

    [Fact]
    public void Existing_supervisor_and_dept_role_must_match_without_transfer()
    {
        var request = Request();
        var snapshot = Snapshot();
        var changed = request with { Members = [request.Members[0] with { SponsorId = "ana" }, request.Members[1]] };
        var availability = snapshot.Availability.Select(a => a.MemberId == "rafael"
            ? a with { DepartmentId = "research" } : a).ToArray();
        var result = Evaluate(changed, snapshot with { Availability = availability });
        Assert.Contains(result.Conflicts, c => c.Code == "SPONSOR_ROUTE_MISMATCH" && c.MemberId == "gabriel");
        Assert.Contains(result.Conflicts, c => c.Code == "DEPARTMENT_ROLE_MISMATCH" && c.MemberId == "rafael");
        Assert.False(result.ReadyForIndependentReview);
    }

    [Fact]
    public void Founding_leaders_audit_health_and_paper_roles_never_become_team_workers()
    {
        var request = Request();
        foreach (var (member, sponsor) in new[] { ("ana", "rebeca"), ("carlos", "ana"), ("miguel", "carlos"),
            ("lucas", "ana"), ("market-btc", "ana") })
        {
            var result = Evaluate(request with { Members = [new(member, sponsor, 1), request.Members[0]] });
            Assert.Contains(result.Conflicts, c => c.Code == "PROTECTED_OR_UNSUPPORTED_ROLE" && c.MemberId == member);
            Assert.False(result.ExecutionAuthorized);
        }
    }

    [Fact]
    public void Reviewer_must_be_distinct_auditor_not_sponsor_or_member()
    {
        var request = Request();
        var result = Evaluate(request with { ReviewerId = "gabriel" });
        Assert.Contains(result.Conflicts, c => c.Code == "INDEPENDENT_AUDITOR_REQUIRED");
        Assert.False(result.ReadyForIndependentReview);
        var pending = Snapshot();
        var availability = pending.Availability.Select(a => a.MemberId == "miguel"
            ? a with { State = "PENDING_HOMOLOGATION" } : a).ToArray();
        Assert.Contains(Evaluate(request, pending with { Availability = availability }).Conflicts,
            c => c.Code == "INDEPENDENT_AUDITOR_REQUIRED");
    }

    [Fact]
    public void Duplicate_aliases_and_unknown_members_fail_closed()
    {
        var request = Request();
        var snapshot = Snapshot();
        var duplicate = request with { Members = [request.Members[0], new("GABRIEL", "rebeca", 1)] };
        Assert.Contains(Evaluate(duplicate).Conflicts, c => c.Code == "DUPLICATE_TEAM_MEMBER");
        var unknown = request with { Members = [request.Members[0], new("missing", "rebeca", 1)] };
        Assert.Contains(Evaluate(unknown).Conflicts, c => c.Code == "UNKNOWN_TEAM_MEMBER");
        var badRoster = snapshot with { Roster = snapshot.Roster.Append(snapshot.Roster[0]).ToArray() };
        Assert.Contains(Evaluate(snapshot: badRoster).Conflicts, c => c.Code == "INVALID_ORGANIZATION_SNAPSHOT");
        var duplicateAvailability = snapshot with
        {
            Availability = snapshot.Availability.Append(snapshot.Availability[0]).ToArray()
        };
        Assert.Contains(Evaluate(snapshot: duplicateAvailability).Conflicts, c => c.Code == "INVALID_AVAILABILITY_SNAPSHOT");
    }

    [Fact]
    public void Team_plan_requires_bounded_research_window_and_objective_digest()
    {
        var request = Request();
        foreach (var changed in new[]
        {
            request with { Purpose = "TRADE" },
            request with { ObjectiveSha256 = "bad" },
            request with { StartsUtc = Now.AddMinutes(-1) },
            request with { EndsUtc = request.StartsUtc.AddDays(15) },
            request with { EndsUtc = request.StartsUtc }
        })
        {
            Assert.Contains(Evaluate(changed).Conflicts, c => c.Code == "INVALID_TEAM_REQUEST");
            Assert.False(Evaluate(changed).ReadyForIndependentReview);
        }
    }

    [Fact]
    public void Digest_is_canonical_and_binds_changed_request_and_snapshot()
    {
        var request = Request();
        var snapshot = Snapshot();
        var first = Evaluate(request, snapshot);
        var orderedDifferently = Evaluate(request with
        {
            Members = request.Members.Reverse().ToArray(),
            StartsUtc = request.StartsUtc.ToOffset(TimeSpan.FromHours(-4))
        }, snapshot with
        {
            Roster = snapshot.Roster.Reverse().ToArray(),
            Availability = snapshot.Availability.Reverse().ToArray(),
            Departments = snapshot.Departments.Reverse().ToArray()
        });
        Assert.NotNull(first.EvidenceSha256);
        Assert.Equal(first.EvidenceSha256, orderedDifferently.EvidenceSha256);
        Assert.NotEqual(first.EvidenceSha256,
            Evaluate(request with { ObjectiveSha256 = new string('B', 64) }, snapshot).EvidenceSha256);
        Assert.NotEqual(first.EvidenceSha256, Evaluate(request, snapshot with
        {
            Availability = snapshot.Availability.Select(a => a.MemberId == "gabriel"
                ? a with { AvailableUnits = 4 } : a).ToArray()
        }).EvidenceSha256);
    }
}
