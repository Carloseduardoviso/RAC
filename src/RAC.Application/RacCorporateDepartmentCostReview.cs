using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacCorporateCostAttribution;

namespace RAC.Application;

/// <summary>
/// Synthetic department/function review of declared economic evidence (22.03/15-17).
/// Uses the existing exact cent allocation, reports only grouped declared metrics,
/// and does not authenticate the roster, population, cost, or benefit of a real source.
/// </summary>
public static class RacCorporateDepartmentCostReview
{
    private const int MaxRecipients = 1000;
    private const int MaxCostLines = 10000;
    private const int MaxAllocationRows = 100000;

    public sealed record Assignment(Recipient Recipient, string DepartmentId, string FunctionId);
    public sealed record Request(string Mode, Period Period, DateOnly AsOf,
        IReadOnlyList<Assignment> Assignments, IReadOnlyList<string> ExpectedCostEvidenceIds,
        IReadOnlyList<string> ExpectedDeliveryEvidenceIds);
    public sealed record Metrics(int RecipientCount, int ActualCostEvidenceRecipients,
        int EstimatedCostEvidenceRecipients, int DeliveredEvidenceRecipients,
        long KnownActualCostCents, long EstimatedCostCents, long? ReviewedDeliveries,
        long? AcceptedDeliveries, decimal? AcceptancePercent, decimal? CostPerAcceptedDeliveryCents,
        long? ObservedBenefitCents, long? EstimatedBenefitCents, long? ObservedBenefitMinusKnownCostCents);
    public sealed record FunctionRow(string DepartmentId, string FunctionId, Metrics Metrics);
    public sealed record DepartmentRow(string DepartmentId, Metrics Metrics);
    public sealed record Report(string Status, IReadOnlyList<FunctionRow> Functions,
        IReadOnlyList<DepartmentRow> Departments, Metrics? Total, IReadOnlyList<string> Findings,
        string? EvidenceSha256)
    {
        public bool EvidencePopulationVerified => false;
        public bool EvidenceContentVerified => false;
        public bool RealCostVerified => false;
        public bool ExecutionAuthorized => false;
        public bool PromotionAuthorized => false;
        public bool BudgetChangeAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public static Report Evaluate(Request request, IReadOnlyList<CostEvidence> costs,
        IReadOnlyList<DeliveryEvidence> deliveries)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(costs);
        ArgumentNullException.ThrowIfNull(deliveries);
        if (request.Mode != RacPatrimonialSimulation.SyntheticMode || request.Period is null ||
            request.Period.Start > request.Period.End || request.Period.End > request.AsOf ||
            request.Period.End.DayNumber - request.Period.Start.DayNumber > 365 ||
            request.Assignments is null || request.Assignments.Count is < 1 or > MaxRecipients ||
            request.ExpectedCostEvidenceIds is null || request.ExpectedCostEvidenceIds.Count > MaxCostLines ||
            request.ExpectedDeliveryEvidenceIds is null || request.ExpectedDeliveryEvidenceIds.Count > MaxRecipients ||
            costs.Count > MaxCostLines || deliveries.Count > MaxRecipients)
            throw Invalid();

        var costSnapshot = costs.Take(MaxCostLines + 1).ToArray();
        var frozenDeliveries = deliveries.Take(MaxRecipients + 1).ToArray();
        if (costSnapshot.Length != costs.Count || costSnapshot.Length > MaxCostLines ||
            frozenDeliveries.Length != deliveries.Count || frozenDeliveries.Length > MaxRecipients)
            throw Invalid();
        var assignments = request.Assignments.ToArray();
        var expectedCosts = request.ExpectedCostEvidenceIds.ToArray();
        var expectedDeliveries = request.ExpectedDeliveryEvidenceIds.ToArray();
        var roster = new Dictionary<Recipient, Assignment>();
        foreach (var assignment in assignments)
            if (assignment is null || assignment.Recipient is null ||
                !ValidIdentity(assignment.Recipient.AgentId) || !ValidIdentity(assignment.Recipient.ModelId) ||
                !ValidIdentity(assignment.DepartmentId) || !ValidIdentity(assignment.FunctionId) ||
                !roster.TryAdd(assignment.Recipient, assignment))
                throw Invalid();

        // Declared expected population is separate from observed input. Alias
        // collisions (including across types) are invalid declarations; observed
        // omissions, extras or duplicate identities refuse the whole report.
        var expectedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in expectedCosts.Concat(expectedDeliveries))
            if (!ValidEvidenceId(id) || !expectedIds.Add(id))
                throw Invalid();

        static Report Mismatch(string reason) => new("DECLARED_POPULATION_MISMATCH",
            Array.Empty<FunctionRow>(), Array.Empty<DepartmentRow>(), null,
            Array.AsReadOnly(new[] { reason }), null);

        if (!PopulationMatches(expectedCosts, costSnapshot.Select(x => x?.EvidenceId)))
            return Mismatch("COST_POPULATION_MISMATCH");
        if (!PopulationMatches(expectedDeliveries, frozenDeliveries.Select(x => x?.EvidenceId)))
            return Mismatch("DELIVERY_POPULATION_MISMATCH");

        // Freeze bounded cost share lists before evaluating or hashing them.
        // The underlying allocation engine remains responsible for validating
        // actual cost/delivery fields, scope, source identity, and exact cents.
        var frozenCosts = new List<CostEvidence>(costSnapshot.Length);
        var totalAllocationRows = 0;
        foreach (var cost in costSnapshot)
        {
            if (cost is null || cost.Shares is null || cost.Shares.Count is < 1 or > MaxRecipients ||
                cost.Shares.Count > MaxAllocationRows - totalAllocationRows)
                throw Invalid();
            totalAllocationRows += cost.Shares.Count;
            frozenCosts.Add(cost with { Shares = Array.AsReadOnly(cost.Shares.ToArray()) });
        }
        var allocation = RacCorporateCostAttribution.Evaluate(request.Period, request.AsOf,
            roster.Keys.ToArray(), frozenCosts, frozenDeliveries);

        // Partition every allocated recipient exactly once. Outputs contain
        // department/function declarations only, never recipient or evidence IDs.
        var rows = allocation.Rows.Select(x => (Declaration: roster[x.Recipient], Allocation: x)).ToArray();
        var total = Summarize(rows.Select(x => x.Allocation).ToArray());
        var functions = rows.GroupBy(x => (x.Declaration.DepartmentId, x.Declaration.FunctionId))
            .OrderBy(x => x.Key.DepartmentId, StringComparer.Ordinal)
            .ThenBy(x => x.Key.FunctionId, StringComparer.Ordinal)
            .Select(x => new FunctionRow(x.Key.DepartmentId, x.Key.FunctionId,
                Summarize(x.Select(y => y.Allocation).ToArray()))).ToArray();
        var departments = rows.GroupBy(x => x.Declaration.DepartmentId, StringComparer.Ordinal)
            .OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => new DepartmentRow(x.Key, Summarize(x.Select(y => y.Allocation).ToArray()))).ToArray();

        if (total.KnownActualCostCents != allocation.TotalKnownActualCostCents ||
            total.EstimatedCostCents != allocation.TotalEstimatedCostCents ||
            !MatchesTotal(total, functions.Select(x => x.Metrics)) ||
            !MatchesTotal(total, departments.Select(x => x.Metrics)))
            throw new InvalidOperationException("Declared department attribution did not reconcile.");

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_DEPARTMENT_COST_REVIEW_V1", request.Mode, request.Period, request.AsOf,
            Assignments = assignments.OrderBy(x => x.Recipient.AgentId, StringComparer.Ordinal)
                .ThenBy(x => x.Recipient.ModelId, StringComparer.Ordinal),
            ExpectedCostEvidenceIds = expectedCosts.Order(StringComparer.Ordinal),
            ExpectedDeliveryEvidenceIds = expectedDeliveries.Order(StringComparer.Ordinal),
            Costs = frozenCosts.OrderBy(x => x.EvidenceId, StringComparer.Ordinal).Select(x => new
            {
                x.EvidenceId, x.SourceKey, x.Period, x.Currency, x.Category, x.AmountCents, x.Estimated,
                Shares = x.Shares.OrderBy(y => y.Recipient.AgentId, StringComparer.Ordinal)
                    .ThenBy(y => y.Recipient.ModelId, StringComparer.Ordinal)
            }),
            Deliveries = frozenDeliveries.OrderBy(x => x.EvidenceId, StringComparer.Ordinal)
        })));
        var complete = total.ActualCostEvidenceRecipients == total.RecipientCount &&
            total.EstimatedCostEvidenceRecipients == 0 && total.DeliveredEvidenceRecipients == total.RecipientCount &&
            total.ObservedBenefitCents.HasValue;
        return new(complete ? "DECLARED_COVERAGE_ONLY" : "DECLARED_PARTIAL_COVERAGE",
            Array.AsReadOnly(functions), Array.AsReadOnly(departments), total, Array.Empty<string>(), digest);
    }

    private static Metrics Summarize(IReadOnlyList<RacCorporateCostAttribution.Row> rows)
    {
        var recipients = rows.Count;
        var actualCoverage = rows.Count(x => x.HasActualCostEvidence);
        var estimateCoverage = rows.Count(x => x.HasEstimatedCostEvidence);
        var delivered = rows.Count(x => x.ReviewedDeliveries.HasValue && x.AcceptedDeliveries.HasValue);
        var cost = rows.Sum(x => x.KnownActualCostCents);
        var estimate = rows.Sum(x => x.EstimatedCostCents);
        long? reviewed = delivered == recipients ? rows.Sum(x => (long)x.ReviewedDeliveries!.Value) : null;
        long? accepted = delivered == recipients ? rows.Sum(x => (long)x.AcceptedDeliveries!.Value) : null;
        long? observedBenefit = rows.All(x => x.ObservedBenefitCents.HasValue)
            ? rows.Sum(x => x.ObservedBenefitCents!.Value) : null;
        long? estimatedBenefit = rows.All(x => x.EstimatedBenefitCents.HasValue)
            ? rows.Sum(x => x.EstimatedBenefitCents!.Value) : null;
        var knownCosts = actualCoverage == recipients && estimateCoverage == 0;
        // Aggregate counts first: the ratio is weighted by reviewed deliveries,
        // not an average of per-agent percentages. Zero is distinct from missing.
        return new(recipients, actualCoverage, estimateCoverage, delivered, cost, estimate, reviewed, accepted,
            reviewed is > 0 ? 100m * accepted!.Value / reviewed.Value : null,
            knownCosts && accepted is > 0 ? (decimal)cost / accepted.Value : null,
            observedBenefit, estimatedBenefit,
            knownCosts && observedBenefit.HasValue ? observedBenefit.Value - cost : null);
    }

    private static bool MatchesTotal(Metrics total, IEnumerable<Metrics> groups)
    {
        var rows = groups.ToArray();
        return rows.Sum(x => x.RecipientCount) == total.RecipientCount &&
            rows.Sum(x => x.ActualCostEvidenceRecipients) == total.ActualCostEvidenceRecipients &&
            rows.Sum(x => x.EstimatedCostEvidenceRecipients) == total.EstimatedCostEvidenceRecipients &&
            rows.Sum(x => x.DeliveredEvidenceRecipients) == total.DeliveredEvidenceRecipients &&
            rows.Sum(x => x.KnownActualCostCents) == total.KnownActualCostCents &&
            rows.Sum(x => x.EstimatedCostCents) == total.EstimatedCostCents;
    }

    private static bool PopulationMatches(string[] expected, IEnumerable<string?> observed)
    {
        var exact = new HashSet<string>(StringComparer.Ordinal);
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in observed)
            if (!ValidEvidenceId(id) || !unique.Add(id!) || !exact.Add(id!))
                return false;
        return exact.SetEquals(expected);
    }

    private static bool ValidIdentity(string? value) =>
        value is { Length: > 0 and <= 80 } && char.IsAsciiLetterOrDigit(value[0]) &&
        value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_' or '.' or ':');

    private static bool ValidEvidenceId(string? value) =>
        value is { Length: > 0 and <= 128 } && value == value.Trim() &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':' or '/');

    private static ArgumentException Invalid() => new("Invalid declared department review scope.");
}
