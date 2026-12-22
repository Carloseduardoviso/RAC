using System.Collections.ObjectModel;
using System.Numerics;

namespace RAC.Application;

/// <summary>Read-only reconciliation of declared economic and delivery observations.
/// Cost evidence is not authenticated telemetry, complete accounting, or authority to spend.
/// </summary>
public static class RacCorporateCostAttribution
{
    private const int MaxRecipients = 1000;
    private const int MaxCostLines = 10000;
    private const int MaxAllocationRows = 100000;
    private const long MaxMoneyCents = 1_000_000_000_000;
    private const long MaxWeight = 1_000_000_000;

    public enum CostCategory { Energy, Hardware, Infrastructure, Data, Software, Other }
    public sealed record Period(DateOnly Start, DateOnly End);
    public sealed record Recipient(string AgentId, string ModelId);
    public sealed record Share(Recipient Recipient, long Weight);
    public sealed record CostEvidence(string EvidenceId, string SourceKey, Period Period,
        string Currency, CostCategory Category, long AmountCents, bool Estimated, IReadOnlyList<Share> Shares);
    public sealed record DeliveryEvidence(string EvidenceId, Period Period, Recipient Recipient,
        int ReviewedDeliveries, int AcceptedDeliveries, long? ObservedBenefitCents, long? EstimatedBenefitCents);

    public sealed record Row(Recipient Recipient, long KnownActualCostCents, bool HasActualCostEvidence,
        long EstimatedCostCents, bool HasEstimatedCostEvidence, int? ReviewedDeliveries, int? AcceptedDeliveries,
        decimal? AcceptancePercent, decimal? KnownCostPerAcceptedDeliveryCents, long? ObservedBenefitCents,
        long? EstimatedBenefitCents, long? ObservedBenefitMinusKnownCostCents, IReadOnlyList<string> EvidenceIds);

    public sealed record Report(Period Period, IReadOnlyList<Row> Rows, long TotalKnownActualCostCents,
        long TotalEstimatedCostCents, IReadOnlyDictionary<CostCategory, long> KnownActualCostsByCategory,
        IReadOnlyDictionary<CostCategory, long> EstimatedCostsByCategory, bool EveryRecipientHasActualCostEvidence,
        bool EveryRecipientHasObservedBenefitEvidence, long? TotalObservedBenefitCents,
        long? ObservedBenefitMinusKnownCostCents)
    {
        public string Currency => "BRL";
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
        public bool PromotionAuthorized => false;
        public bool BudgetChangeAuthorized => false;
    }

    private sealed class Accumulator
    {
        public long ActualCost;
        public bool HasActual;
        public long EstimatedCost;
        public bool HasEstimate;
        public DeliveryEvidence? Delivery;
        public List<string> EvidenceIds { get; } = [];
    }

    public static Report Evaluate(Period period, DateOnly asOf, IReadOnlyList<Recipient> roster,
        IReadOnlyList<CostEvidence> costEvidence, IReadOnlyList<DeliveryEvidence> deliveryEvidence)
    {
        ArgumentNullException.ThrowIfNull(period);
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(costEvidence);
        ArgumentNullException.ThrowIfNull(deliveryEvidence);
        if (period.Start > period.End || period.End > asOf ||
            period.End.DayNumber - period.Start.DayNumber > 365 ||
            roster.Count is < 1 or > MaxRecipients || costEvidence.Count > MaxCostLines ||
            deliveryEvidence.Count > roster.Count)
            throw new ArgumentException("Invalid reporting scope.");

        var recipients = new Dictionary<Recipient, Accumulator>();
        foreach (var recipient in roster)
            if (!ValidRecipient(recipient) || !recipients.TryAdd(recipient, new()))
                throw new ArgumentException("Invalid or duplicate cost recipient.", nameof(roster));

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sourceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var actualByCategory = new Dictionary<CostCategory, long>();
        var estimatedByCategory = new Dictionary<CostCategory, long>();
        var allocationCount = 0;

        foreach (var cost in costEvidence)
        {
            if (cost is null || !ValidEvidenceKey(cost.EvidenceId) || !ids.Add(cost.EvidenceId) ||
                !ValidEvidenceKey(cost.SourceKey) || !sourceKeys.Add(cost.SourceKey) ||
                cost.Period != period || cost.Currency != "BRL" || !Enum.IsDefined(cost.Category) ||
                cost.AmountCents is < 0 or > MaxMoneyCents ||
                cost.Shares is null || cost.Shares.Count is < 1 or > MaxRecipients)
                throw new ArgumentException("Invalid or duplicate cost evidence.", nameof(costEvidence));

            allocationCount += cost.Shares.Count;
            if (allocationCount > MaxAllocationRows)
                throw new ArgumentException("Cost attribution exceeds allocation limit.", nameof(costEvidence));

            var seen = new HashSet<Recipient>();
            long totalWeight = 0;
            foreach (var share in cost.Shares)
            {
                if (share is null || !ValidRecipient(share.Recipient) ||
                    !recipients.ContainsKey(share.Recipient) || !seen.Add(share.Recipient) ||
                    share.Weight is < 1 or > MaxWeight)
                    throw new ArgumentException("Invalid cost allocation.", nameof(costEvidence));
                totalWeight += share.Weight;
            }

            // Exact integer arithmetic preserves each declared cost line even at the bounded maximum.
            // Largest remainder with ordinal tie-break disallows order-dependent cent allocation.
            var allocations = cost.Shares.Select(share =>
            {
                var quotient = BigInteger.DivRem((BigInteger)cost.AmountCents * share.Weight,
                    totalWeight, out var remainder);
                return (share.Recipient, Cents: (long)quotient, Remainder: remainder);
            }).OrderByDescending(x => x.Remainder)
              .ThenBy(x => x.Recipient.AgentId, StringComparer.Ordinal)
              .ThenBy(x => x.Recipient.ModelId, StringComparer.Ordinal).ToArray();

            var leftover = cost.AmountCents - allocations.Sum(x => x.Cents);
            for (int i = 0; i < allocations.Length; i++)
            {
                var allocation = allocations[i];
                var cents = allocation.Cents + (i < leftover ? 1L : 0L);
                var recipient = recipients[allocation.Recipient];
                if (cost.Estimated)
                {
                    recipient.EstimatedCost += cents;
                    recipient.HasEstimate = true;
                }
                else
                {
                    recipient.ActualCost += cents;
                    recipient.HasActual = true;
                }
                recipient.EvidenceIds.Add(cost.EvidenceId);
            }

            var categoryTotals = cost.Estimated ? estimatedByCategory : actualByCategory;
            categoryTotals[cost.Category] = categoryTotals.GetValueOrDefault(cost.Category) + cost.AmountCents;
        }

        foreach (var delivery in deliveryEvidence)
        {
            if (delivery is null || !ValidEvidenceKey(delivery.EvidenceId) || !ids.Add(delivery.EvidenceId) ||
                delivery.Period != period || !ValidRecipient(delivery.Recipient) ||
                !recipients.TryGetValue(delivery.Recipient, out var recipient) || recipient.Delivery is not null ||
                delivery.ReviewedDeliveries is < 0 or > 10_000_000 ||
                delivery.AcceptedDeliveries < 0 || delivery.AcceptedDeliveries > delivery.ReviewedDeliveries ||
                delivery.ObservedBenefitCents is < 0 or > MaxMoneyCents ||
                delivery.EstimatedBenefitCents is < 0 or > MaxMoneyCents)
                throw new ArgumentException("Invalid or duplicate delivery evidence.", nameof(deliveryEvidence));
            recipient.Delivery = delivery;
            recipient.EvidenceIds.Add(delivery.EvidenceId);
        }

        var rows = recipients.OrderBy(x => x.Key.AgentId, StringComparer.Ordinal)
            .ThenBy(x => x.Key.ModelId, StringComparer.Ordinal)
            .Select(pair =>
            {
                var item = pair.Value;
                var delivery = item.Delivery;
                var known = item.HasActual && !item.HasEstimate;
                var accepted = delivery?.AcceptedDeliveries;
                var reviewed = delivery?.ReviewedDeliveries;
                var benefit = delivery?.ObservedBenefitCents;
                return new Row(pair.Key, item.ActualCost, item.HasActual, item.EstimatedCost, item.HasEstimate,
                    reviewed, accepted, reviewed is > 0 ? 100m * accepted!.Value / reviewed.Value : null,
                    known && accepted is > 0 ? (decimal)item.ActualCost / accepted.Value : null,
                    benefit, delivery?.EstimatedBenefitCents,
                    known && benefit.HasValue ? benefit.Value - item.ActualCost : null,
                    Array.AsReadOnly(item.EvidenceIds.Order(StringComparer.Ordinal).ToArray()));
            }).ToArray();

        var totalActual = actualByCategory.Values.Sum();
        var totalEstimate = estimatedByCategory.Values.Sum();
        if (rows.Sum(x => x.KnownActualCostCents) != totalActual ||
            rows.Sum(x => x.EstimatedCostCents) != totalEstimate)
            throw new InvalidOperationException("Cost allocation did not reconcile.");

        var actualCoverage = rows.All(x => x.HasActualCostEvidence);
        var benefitCoverage = rows.All(x => x.ObservedBenefitCents.HasValue);
        long? totalBenefit = benefitCoverage ? rows.Sum(x => x.ObservedBenefitCents!.Value) : null;
        return new(period, Array.AsReadOnly(rows), totalActual, totalEstimate,
            new ReadOnlyDictionary<CostCategory, long>(actualByCategory),
            new ReadOnlyDictionary<CostCategory, long>(estimatedByCategory),
            actualCoverage, benefitCoverage, totalBenefit,
            actualCoverage && benefitCoverage && rows.All(x => !x.HasEstimatedCostEvidence)
                ? totalBenefit!.Value - totalActual : null);
    }

    private static bool ValidRecipient(Recipient? recipient) =>
        recipient is not null && ValidIdentity(recipient.AgentId) && ValidIdentity(recipient.ModelId);

    private static bool ValidIdentity(string? value) =>
        value is { Length: > 0 and <= 80 } && char.IsAsciiLetterOrDigit(value[0]) &&
        value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_' or '.' or ':');

    private static bool ValidEvidenceKey(string? value) =>
        value is { Length: > 0 and <= 128 } && value == value.Trim() &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':' or '/');
}
