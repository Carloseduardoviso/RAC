using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Temporary research team proposal over declared evidence. No registration, allocation,
/// change to reporting hierarchy, permission, communication, reservation or execution.
/// </summary>
public static class RacTemporaryTeamPlanning
{
    public sealed record MemberRequest(string MemberId, string SponsorId, int RequestedUnits);
    public sealed record Request(string TeamId, string Purpose, string ObjectiveSha256,
        DateTimeOffset StartsUtc, DateTimeOffset EndsUtc, string ReviewerId, IReadOnlyList<MemberRequest> Members);
    public sealed record Availability(string MemberId, string DepartmentId, string State,
        int AvailableUnits, bool ProtectedDuty);
    public sealed record Commitment(string TeamId, string MemberId, DateTimeOffset StartsUtc, DateTimeOffset EndsUtc);
    public sealed record Snapshot(DateTimeOffset ObservedUtc, bool CalendarCompleteDeclared,
        IReadOnlyList<RacOrganization.Agent> Roster, IReadOnlyList<RacDepartmentPolicy.Department> Departments,
        IReadOnlyList<Availability> Availability, IReadOnlyList<Commitment> Commitments);
    public sealed record Conflict(string Code, string? MemberId = null);
    public sealed record Result(string Status, bool ReadyForIndependentReview, long RequestedUnits,
        IReadOnlyList<Conflict> Conflicts, string? EvidenceSha256)
    {
        public bool ReservationAuthorized => false;
        public bool AccessAuthorized => false;
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public static Result Evaluate(Request request, Snapshot snapshot, DateTimeOffset now, TimeSpan maxSnapshotAge)
    {
        if (request is null || !ValidId(request.TeamId) || request.Purpose != "RESEARCH_ISOLATED" ||
            !Digest(request.ObjectiveSha256) || !ValidId(request.ReviewerId) || now == default ||
            request.StartsUtc < now || request.EndsUtc <= request.StartsUtc ||
            request.EndsUtc - request.StartsUtc > TimeSpan.FromDays(14) ||
            request.StartsUtc - now > TimeSpan.FromDays(14) ||
            request.Members is null || request.Members.Count is < 2 or > 50 ||
            request.Members.Any(m => m is null || !ValidId(m.MemberId) ||
                !ValidId(m.SponsorId) || m.RequestedUnits <= 0 || m.RequestedUnits > 100000))
            return Blocked("INVALID_TEAM_REQUEST");
        if (snapshot is null || maxSnapshotAge <= TimeSpan.Zero || maxSnapshotAge > TimeSpan.FromHours(1) ||
            snapshot.Roster is null || snapshot.Roster.Count > 1000 ||
            snapshot.Departments is null || snapshot.Departments.Count > 100 ||
            snapshot.Availability is null || snapshot.Availability.Count > 1000 ||
            snapshot.Commitments is null || snapshot.Commitments.Count > 10000)
            return Blocked("INVALID_ORGANIZATION_SNAPSHOT");

        var members = request.Members.ToArray();
        var roster = snapshot.Roster.ToArray();
        var departments = snapshot.Departments.ToArray();
        var availability = snapshot.Availability.ToArray();
        var commitments = snapshot.Commitments.ToArray();
        try { RacOrganizationHierarchy.Validate(roster); }
        catch (ArgumentException) { return Blocked("INVALID_ORGANIZATION_SNAPSHOT"); }
        var agents = roster.ToDictionary(a => a.Id, StringComparer.Ordinal);

        // The existing founding roles cannot be disguised as optional work in a declaration.
        if (RacOrganization.All.Any(a => agents.TryGetValue(a.Id, out var current) && current.Role != a.Role) ||
            roster.Any(a => RacOrganization.All.Any(known =>
                string.Equals(a.Id, known.Id, StringComparison.OrdinalIgnoreCase) && a.Id != known.Id)))
            return Blocked("INVALID_ORGANIZATION_SNAPSHOT");

        if (departments.Any(d => d is null || !ValidId(d.Id) || d.Roles is null ||
                d.Roles.Count is < 1 or > 50) ||
            departments.Select(d => d.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != departments.Length)
            return Blocked("INVALID_DEPARTMENT_SNAPSHOT");
        try
        {
            foreach (var d in departments)
            {
                var canonical = RacDepartmentPolicy.Create(d.Id, d.Name, d.Roles);
                if (canonical.Id != d.Id || canonical.Name != d.Name ||
                    !canonical.Roles.SequenceEqual(d.Roles, StringComparer.Ordinal))
                    return Blocked("INVALID_DEPARTMENT_SNAPSHOT");
            }
        }
        catch (ArgumentException) { return Blocked("INVALID_DEPARTMENT_SNAPSHOT"); }
        var byDepartment = departments.ToDictionary(d => d.Id, StringComparer.Ordinal);
        if (availability.Any(a => a is null || !ValidId(a.MemberId) || !agents.ContainsKey(a.MemberId) ||
                !ValidId(a.DepartmentId) || !byDepartment.ContainsKey(a.DepartmentId) ||
                !ValidId(a.State) || a.AvailableUnits is < 0 or > 100000) ||
            availability.Select(a => a.MemberId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != availability.Length)
            return Blocked("INVALID_AVAILABILITY_SNAPSHOT");
        var byAvailability = availability.ToDictionary(a => a.MemberId, StringComparer.Ordinal);
        if (commitments.Any(c => c is null || !ValidId(c.TeamId) || !ValidId(c.MemberId) ||
                !agents.ContainsKey(c.MemberId) || c.StartsUtc == default || c.EndsUtc <= c.StartsUtc) ||
            commitments.GroupBy(c => (c.TeamId.ToUpperInvariant(), c.MemberId)).Any(g => g.Count() != 1))
            return Blocked("INVALID_CALENDAR_SNAPSHOT");

        var conflicts = new List<Conflict>();
        void Flag(string code, string? member = null) => conflicts.Add(new(code, member));
        if (!snapshot.CalendarCompleteDeclared || snapshot.ObservedUtc == default ||
            snapshot.ObservedUtc > now || now - snapshot.ObservedUtc > maxSnapshotAge)
            Flag("FRESH_COMPLETE_CALENDAR_REQUIRED");
        if (commitments.Any(c => string.Equals(c.TeamId, request.TeamId, StringComparison.OrdinalIgnoreCase)))
            Flag("TEAM_ID_ALREADY_PRESENT");
        if (members.Select(m => m.MemberId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != members.Length)
            Flag("DUPLICATE_TEAM_MEMBER");

        if (!agents.TryGetValue(request.ReviewerId, out var reviewer) || reviewer.Role != "AUDIT" ||
            !byAvailability.TryGetValue(request.ReviewerId, out var reviewerState) ||
            reviewerState.State != "REGISTERED" ||
            !byDepartment[reviewerState.DepartmentId].Active ||
            !byDepartment[reviewerState.DepartmentId].Roles.Contains("AUDIT", StringComparer.Ordinal) ||
            members.Any(m => string.Equals(m.MemberId, request.ReviewerId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.SponsorId, request.ReviewerId, StringComparison.OrdinalIgnoreCase)))
            Flag("INDEPENDENT_AUDITOR_REQUIRED");

        foreach (var member in members)
        {
            var id = member.MemberId;
            if (!agents.TryGetValue(id, out var agent))
            {
                Flag("UNKNOWN_TEAM_MEMBER", id);
                continue;
            }
            if (agent.Role is not ("MARKET_DISCOVERY" or "QUANTITATIVE_RESEARCH" or
                "CAPITAL_ANALYSIS" or "LIQUIDITY_COST_ANALYSIS"))
                Flag("PROTECTED_OR_UNSUPPORTED_ROLE", id);

            if (agent.ReportsTo != member.SponsorId || !agents.ContainsKey(member.SponsorId) ||
                members.Any(m => string.Equals(m.MemberId, member.SponsorId, StringComparison.OrdinalIgnoreCase)))
                Flag("SPONSOR_ROUTE_MISMATCH", id);
            if (!byAvailability.TryGetValue(id, out var state))
                Flag("MEMBER_AVAILABILITY_REQUIRED", id);
            else
            {
                if (state.State != "REGISTERED") Flag("MEMBER_NOT_REGISTERED", id);
                if (state.ProtectedDuty) Flag("PROTECTED_DUTY", id);
                if (state.AvailableUnits < member.RequestedUnits) Flag("INSUFFICIENT_DECLARED_CAPACITY", id);
                var department = byDepartment[state.DepartmentId];
                if (!department.Active || !department.Roles.Contains(agent.Role, StringComparer.Ordinal))
                    Flag("DEPARTMENT_ROLE_MISMATCH", id);
            }
            // Conservatively flag any overlapping temporary commitment; not a scheduling engine.
            if (commitments.Any(c => c.MemberId == id &&
                c.StartsUtc < request.EndsUtc && request.StartsUtc < c.EndsUtc))
                Flag("SCHEDULE_CONFLICT", id);
        }

        var ordered = conflicts.Distinct().OrderBy(c => c.Code, StringComparer.Ordinal)
            .ThenBy(c => c.MemberId, StringComparer.Ordinal).ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_TEMPORARY_TEAM_PROPOSAL_V1",
            request.TeamId, request.Purpose, Objective = request.ObjectiveSha256.ToUpperInvariant(),
            Starts = request.StartsUtc.ToUniversalTime(), Ends = request.EndsUtc.ToUniversalTime(),
            request.ReviewerId,
            Members = members.OrderBy(m => m.MemberId, StringComparer.Ordinal).ThenBy(m => m.SponsorId, StringComparer.Ordinal)
                .ThenBy(m => m.RequestedUnits).ToArray(),
            Observed = snapshot.ObservedUtc.ToUniversalTime(), Now = now.ToUniversalTime(),
            MaxAgeTicks = maxSnapshotAge.Ticks, snapshot.CalendarCompleteDeclared,
            Roster = roster.OrderBy(a => a.Id, StringComparer.Ordinal).ToArray(),
            Departments = departments.OrderBy(d => d.Id, StringComparer.Ordinal)
                .Select(d => new { d.Id, d.Name, d.Active, d.Essential, Roles = d.Roles.Order(StringComparer.Ordinal).ToArray() }).ToArray(),
            Availability = availability.OrderBy(a => a.MemberId, StringComparer.Ordinal).ToArray(),
            Commitments = commitments.OrderBy(c => c.TeamId, StringComparer.Ordinal).ThenBy(c => c.MemberId, StringComparer.Ordinal)
                .Select(c => c with { StartsUtc = c.StartsUtc.ToUniversalTime(), EndsUtc = c.EndsUtc.ToUniversalTime() }).ToArray(),
            Conflicts = ordered
        })));
        bool ready = ordered.Length == 0;
        return new(ready ? "DECLARED_TEAM_REVIEW_REQUIRED" : "TEAM_PROPOSAL_BLOCKED", ready,
            members.Sum(m => (long)m.RequestedUnits), Array.AsReadOnly(ordered), digest);
    }

    private static Result Blocked(string code) =>
        new("TEAM_PROPOSAL_BLOCKED", false, 0, Array.AsReadOnly(new[] { new Conflict(code) }), null);

    private static bool ValidId(string? value) => value is { Length: > 0 and <= 80 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    private static bool Digest(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
}
