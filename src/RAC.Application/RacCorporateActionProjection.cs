using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Offline synthetic rehearsal of split/grouping quantity and basis conservation
/// (11.13). A declaration is not a verified corporate action or ownership proof.
/// Only caller-declared PAPER whole-unit positions in this narrow fixture scope
/// are supported; no custody, fractional settlement, pricing, taxes, or orders.
/// </summary>
public static class RacCorporateActionProjection
{
    private const int MaxRows = 10000;

    public sealed record Position(Guid PortfolioId, Guid AccountId, string Environment,
        RacInstrumentIdentity Identity, long Quantity, decimal TotalCostBasis, DateTimeOffset AsOfUtc);
    public sealed record ActionReceipt(string EventId, RacInstrumentIdentity Identity, string Kind,
        long Numerator, long Denominator, DateTimeOffset EffectiveUtc, DateTimeOffset ObservedUtc,
        DateTimeOffset AvailableUtc, string SourceId, string SourceSha256);
    public sealed record AppliedAction(string EventId, string Kind, long Numerator, long Denominator,
        long QuantityBefore, long QuantityAfter, DateTimeOffset EffectiveUtc,
        string SourceId, string SourceSha256);
    public sealed record Projection(Guid PortfolioId, Guid AccountId, string? Environment,
        RacInstrumentIdentity? Identity, DateTimeOffset AsOfUtc, string Reason, long? ProjectedQuantity,
        decimal? TotalCostBasis, IReadOnlyList<AppliedAction> AppliedEvents, string? EvidenceSha256)
    {
        // Exact rational average rather than a rounded decimal division.
        public decimal? AverageCostNumerator => TotalCostBasis;
        public long? AverageCostDenominator => ProjectedQuantity;
        public bool ListingVerified => false;
        public bool EntitlementVerified => false;
        public bool SourceVerified => false;
        public bool ReceiptVerified => false;
        public bool TaxTreatmentVerified => false;
        public bool TradingAuthorized => false;
    }

    public static Projection Build(Position? position, IReadOnlyList<ActionReceipt>? actions, DateTimeOffset asOf)
    {
        asOf = asOf.ToUniversalTime();
        Projection Block(string reason) => new(position?.PortfolioId ?? Guid.Empty,
            position?.AccountId ?? Guid.Empty, position?.Environment, position?.Identity,
            asOf, reason, null, null, Array.Empty<AppliedAction>(), null);
        if (position is null || position.PortfolioId == Guid.Empty || position.AccountId == Guid.Empty ||
            position.Environment != "PAPER" || !ValidIdentity(position.Identity) ||
            position.Quantity <= 0 || position.TotalCostBasis < 0 ||
            position.AsOfUtc == default || asOf == default || position.AsOfUtc > asOf)
            return Block("INVALID_POSITION");
        if (actions is null || actions.Count > MaxRows || actions.Any(x => x is null))
            return Block("INVALID_INPUT_BOUNDARY");

        position = position with { AsOfUtc = position.AsOfUtc.ToUniversalTime() };

        // Unknown-at-cutoff payload is not inspected, selected, or hashed.
        // A known future-effective declaration is visible metadata but does
        // not change the position before its declared effective timestamp.
        var known = actions.Where(x => x.AvailableUtc <= asOf).Select(x => x with
        {
            EffectiveUtc = x.EffectiveUtc.ToUniversalTime(),
            ObservedUtc = x.ObservedUtc.ToUniversalTime(),
            AvailableUtc = x.AvailableUtc.ToUniversalTime()
        }).ToArray();
        foreach (var action in known)
        {
            // Exact complete identity, not ticker-only matching or silently
            // applying another asset's declaration to this account position.
            if (action.Identity != position.Identity)
                return Block("SCOPE_MISMATCH");
            if (!ValidAction(action))
                return Block("INVALID_EVENT");
        }

        var canonical = known.Distinct().OrderBy(x => x.EffectiveUtc)
            .ThenBy(x => x.EventId, StringComparer.Ordinal).ToArray();
        if (canonical.GroupBy(x => x.EventId, StringComparer.Ordinal).Any(x => x.Count() != 1))
            return Block("CONFLICTING_EVENT");

        var effective = canonical.Where(x => x.EffectiveUtc <= asOf).ToArray();
        // Without custody evidence, an event at or before the input snapshot
        // may already be reflected. Do not skip or apply it on assumption.
        if (effective.Any(x => x.EffectiveUtc <= position.AsOfUtc))
            return Block("BASELINE_RECONCILIATION_REQUIRED");
        if (effective.GroupBy(x => x.EffectiveUtc).Any(x => x.Count() != 1))
            return Block("AMBIGUOUS_EFFECTIVE_TIME");

        long quantity = position.Quantity;
        var receipts = new List<AppliedAction>(effective.Length);
        foreach (var action in effective)
        {
            // Integer rational arithmetic: no intermediate long overflow,
            // decimal rounding, fractional truncation, or inferred cash.
            var next = BigInteger.DivRem((BigInteger)quantity * action.Numerator,
                action.Denominator, out var remainder);
            if (!remainder.IsZero)
                return Block("FRACTIONAL_RECONCILIATION_REQUIRED");
            if (next > long.MaxValue || next <= 0)
                return Block("QUANTITY_OVERFLOW");
            var adjusted = (long)next;
            receipts.Add(new(action.EventId, action.Kind, action.Numerator, action.Denominator,
                quantity, adjusted, action.EffectiveUtc, action.SourceId, action.SourceSha256));
            quantity = adjusted;
        }

        // Hash only this declared evidence cohort and the exact position/account
        // boundary. Canonical decimal format prevents representational replay
        // differences; the digest is not an authoritative source signature.
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_CORPORATE_ACTION_PROJECTION_V1",
            AsOfUtc = asOf,
            Baseline = new
            {
                position.PortfolioId, position.AccountId, position.Environment,
                position.Identity.Market, position.Identity.Symbol,
                AssetClass = position.Identity.AssetClass.ToString(),
                position.Identity.QuoteCurrency, position.Identity.BaseAsset,
                position.Quantity, TotalCostBasis = position.TotalCostBasis.ToString("G29", CultureInfo.InvariantCulture),
                position.AsOfUtc
            },
            KnownActions = canonical.Select(x => new
            {
                x.EventId, x.Kind, x.Numerator, x.Denominator, x.EffectiveUtc,
                x.ObservedUtc, x.AvailableUtc, x.SourceId, x.SourceSha256
            })
        })));
        // Total basis remains exactly the input number across every whole-unit
        // ratio. Publish only after the whole chain is successfully reconciled.
        return new(position.PortfolioId, position.AccountId, position.Environment, position.Identity,
            asOf, effective.Length == 0 ? "NO_EFFECTIVE_DECLARATIONS" : "SYNTHETIC_PROJECTION",
            quantity, position.TotalCostBasis, receipts.AsReadOnly(), digest);
    }

    private static bool ValidIdentity(RacInstrumentIdentity? identity) =>
        identity is
        {
            Market: "B3", QuoteCurrency: "BRL", BaseAsset: null,
            AssetClass: RacAssetClass.Equity or RacAssetClass.RealEstateFund,
            Symbol.Length: >= 2 and <= 32
        } && identity.Symbol.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9');

    private static bool ValidAction(ActionReceipt x) =>
        ValidToken(x.EventId) && ValidToken(x.SourceId) &&
        x.SourceSha256 is { Length: 64 } &&
        x.SourceSha256.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F') &&
        x.SourceSha256.Any(c => c != '0') &&
        x.EffectiveUtc != default && x.ObservedUtc != default && x.AvailableUtc != default &&
        x.ObservedUtc <= x.AvailableUtc &&
        x.Numerator > 0 && x.Denominator > 0 &&
        (x.Kind == "SPLIT" && x.Numerator > x.Denominator ||
         x.Kind == "GROUPING" && x.Numerator < x.Denominator);

    private static bool ValidToken(string? value) => value is { Length: > 0 and <= 80 } &&
        value.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-');
}
