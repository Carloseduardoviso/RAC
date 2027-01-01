using System.Security.Cryptography;
using System.Text.Json;
using Account = RAC.Application.RacSyntheticPortfolioCashReview.ExpectedAccount;

namespace RAC.Application;

/// <summary>
/// Offline comparison of explicitly declared fictional balance and catalogue observations.
/// The router balance does not carry currency, asset or observation time; these labels
/// are supplied by the caller and are not verified. Available cash need not be accounting
/// closing cash in an operational system. This exercise compares numbers only, not
/// settlement, custody, execution, valuation, financial authority or completeness of coverage.
/// </summary>
public static class RacSyntheticPortfolioBalanceReconciliation
{
    public sealed record Mapping(string Source, Account Scope, string AssetId);
    public sealed record Observation(string Source, DateOnly DeclaredAsOf, string DeclaredCurrency,
        string DeclaredAssetId, RacPaperRoutingSimulation.Balance Balance);
    public sealed record Row(Mapping Mapping, string CashStatus, string QuantityStatus,
        long? FixtureCashMinorUnits, long? DeclaredCashMinorUnits,
        decimal? FixtureQuantity, decimal? DeclaredQuantity);
    public sealed record Report(DateOnly DeclaredAsOf, string SnapshotSha256,
        IReadOnlyList<Row> Rows, string EvidenceSha256)
    {
        // Completeness covers only the explicit mappings, not every portfolio or source.
        public bool DeclaredMatchComplete => Rows.Count > 0 &&
            Rows.All(r => r.CashStatus == "MATCH" && r.QuantityStatus == "MATCH");
        public string Scope => "DECLARED_BALANCE_COMPARISON_ONLY";
        public bool ObservationTimeVerified => false;
        public bool ObservationCurrencyVerified => false;
        public bool ObservationAssetVerified => false;
        public bool TradingAuthorized => false;
        public bool TransferAuthorized => false;
        public bool CustodyVerified => false;
        public bool SettlementVerified => false;
    }

    public static Report Compare(RacSyntheticPortfolioCombinedSnapshot snapshot,
        IReadOnlyList<Mapping> mappings, IReadOnlyList<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(mappings);
        ArgumentNullException.ThrowIfNull(observations);
        if (mappings.Count is < 1 or > 26 || observations.Count > 26)
            throw new ArgumentException("Invalid fictional mapping coverage.");

        var declared = mappings.ToArray();
        var supplied = observations.ToArray();
        if (declared.Length is < 1 or > 26 || supplied.Length > 26 ||
            declared.Any(m => m is null || !FictionalSource(m.Source) || m.Scope is null ||
                m.Scope.Currency != "BRL" || !Synthetic(m.Scope.PortfolioId) ||
                !Synthetic(m.Scope.InstitutionId) || !Synthetic(m.Scope.AccountId) || !Synthetic(m.AssetId)) ||
            declared.Select(m => m.Source).Distinct(StringComparer.Ordinal).Count() != declared.Length ||
            declared.Select(m => m.Scope).Distinct().Count() != declared.Length)
            throw new ArgumentException("Invalid or ambiguous fictional mapping.");

        var bySource = declared.ToDictionary(m => m.Source, StringComparer.Ordinal);
        var known = new Dictionary<string, Observation>(StringComparer.Ordinal);
        var review = snapshot.Report;
        foreach (var observation in supplied)
        {
            if (observation is null || observation.Source is null || !bySource.TryGetValue(observation.Source, out var map) ||
                observation.DeclaredAsOf != review.AsOf || observation.DeclaredCurrency != map.Scope.Currency ||
                observation.DeclaredAssetId != map.AssetId || observation.Balance is null ||
                observation.Balance.AvailableCashCents is < 0 or > 100_000_000_000 ||
                observation.Balance.AvailableInventory is < 0 or > 100_000 ||
                !known.TryAdd(observation.Source, observation))
                throw new ArgumentException("Unexpected, inconsistent or duplicate fictional observation.");
        }

        var rows = new List<Row>();
        foreach (var map in declared.OrderBy(m => m.Source, StringComparer.Ordinal))
        {
            var account = review.Accounts.SingleOrDefault(a => a.Scope == map.Scope);
            var positions = review.PositionReview.Accounts.SingleOrDefault(a => a.Scope == map.Scope);
            var group = review.Portfolios.SingleOrDefault(p =>
                p.PortfolioId == map.Scope.PortfolioId && p.Currency == map.Scope.Currency);
            // The cash export contains group totals only. An ambiguous multi-account group
            // must never be allocated to an individual fixture by guesswork.
            if (account is null || positions is null || group is null || group.ExpectedAccounts != 1)
                throw new ArgumentException("Mapping requires an exact single-account fictional BRL group.");

            long? cash = account.CashStatus == "RECONCILED" ? group.ClosingCashMinorUnits : null;
            // A complete, reconciled and explicitly empty position statement establishes zero.
            // A nonempty statement for another asset says nothing about the mapped asset.
            decimal? quantity = positions.Status == "RECONCILED"
                ? positions.Positions.Count == 0 ? 0m :
                    positions.Positions.SingleOrDefault(p => p.AssetId == map.AssetId)?.Observed?.Quantity
                : null;
            known.TryGetValue(map.Source, out var observation);
            long? balanceCash = observation?.Balance.AvailableCashCents;
            decimal? balanceQuantity = observation?.Balance.AvailableInventory;
            rows.Add(new(map, CompareValue(balanceCash, cash), CompareValue(balanceQuantity, quantity),
                balanceCash, cash, balanceQuantity, quantity));
        }

        var evidence = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_DECLARED_SYNTHETIC_BALANCE_COMPARISON_V1",
            DeclaredAsOf = review.AsOf, snapshot.SnapshotSha256, Rows = rows
        })));
        return new(review.AsOf, snapshot.SnapshotSha256, rows.AsReadOnly(), evidence);
    }

    private static string CompareValue<T>(T? left, T? right) where T : struct =>
        !left.HasValue || !right.HasValue ? "NOT_OBSERVED" :
            EqualityComparer<T>.Default.Equals(left.Value, right.Value) ? "MATCH" : "MISMATCH";

    private static bool FictionalSource(string? value) => value is { Length: 9 } &&
        value.StartsWith("EXEMPLO_", StringComparison.Ordinal) && value[8] is >= 'A' and <= 'Z';
    private static bool Synthetic(string? value) => value is { Length: > 6 and <= 64 } &&
        value.StartsWith("SYNTH_", StringComparison.Ordinal) &&
        value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
}
