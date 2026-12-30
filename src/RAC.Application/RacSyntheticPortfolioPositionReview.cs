using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Account = RAC.Application.RacSyntheticPortfolioCashReview.ExpectedAccount;

namespace RAC.Application;

/// <summary>
/// Offline reconciliation of two sets of declared fictional positions.
/// No fill replay, broker connection, source authentication, custody or authority.
/// </summary>
public static class RacSyntheticPortfolioPositionReview
{
    private const int MaxAccounts = 100, MaxPositions = 1000;
    private const long MaxMinorUnits = 1_000_000_000_000;

    public sealed record Position(string AssetId, string AssetClass, decimal Quantity, long CostBasisMinorUnits, long MarkedMinorUnits);
    public sealed record Declaration(Account Scope, IReadOnlyList<Position> Positions);
    public sealed record Statement(Account Scope, DateOnly AsOf, IReadOnlyList<Position> Positions);
    public sealed record PositionReview(string AssetId, Position? Expected, Position? Observed, string Status);
    public sealed record AccountReview(Account Scope, string Status, IReadOnlyList<PositionReview> Positions);
    public sealed record AssetRow(string AssetId, string AssetClass, decimal? Quantity, long? CostBasisMinorUnits,
        long? MarkedMinorUnits, long? UnrealizedMinorUnits);
    public sealed record ClassRow(string AssetClass, int AssetCount, long? CostBasisMinorUnits, long? MarkedMinorUnits, long? UnrealizedMinorUnits);
    public sealed record PortfolioRow(string PortfolioId, int PortfolioVersion, string PortfolioName, string Currency,
        int ExpectedAccounts, int ReconciledAccounts, long? CostBasisMinorUnits, long? MarkedMinorUnits,
        long? UnrealizedMinorUnits, IReadOnlyList<AssetRow> Assets, IReadOnlyList<ClassRow> Classes);
    public sealed record Report(DateOnly AsOf, IReadOnlyList<AccountReview> Accounts, IReadOnlyList<PortfolioRow> Portfolios,
        string EvidenceSha256)
    {
        public bool Complete => Accounts.Count > 0 && Accounts.All(x => x.Status == "RECONCILED");
        public string Scope => "SYNTHETIC_ONLY";
        public bool TradingAuthorized => false;
        public bool TransferAuthorized => false;
        public bool CustodyVerified => false;
        public bool MarketPricesVerified => false;
    }

    public static Report Build(RacSyntheticPortfolioRegistry registry, DateOnly asOf,
        IReadOnlyList<Declaration> declarations, IReadOnlyList<Statement> statements)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(declarations);
        ArgumentNullException.ThrowIfNull(statements);
        if (asOf == default || declarations.Count is < 1 or > MaxAccounts || statements.Count > MaxAccounts)
            throw new ArgumentException("Invalid fictional position review scope.");

        var revisions = registry.List().ToDictionary(x => x.Id, StringComparer.Ordinal);
        if (revisions.Values.Any(x => DateOnly.FromDateTime(x.RecordedUtc.UtcDateTime) > asOf))
            throw new ArgumentException("Current fictional revision is newer than observation date.");
        var expected = new Dictionary<(string, string, string), Declaration>();
        var observed = new Dictionary<(string, string, string), Statement>();
        var classes = new Dictionary<string, string>(StringComparer.Ordinal);
        var expectedCount = 0;
        var observedCount = 0;
        foreach (var d in declarations)
        {
            if (d is null || !Valid(d.Scope) || !revisions.ContainsKey(d.Scope.PortfolioId))
                throw new ArgumentException("Invalid declared fictional account.");
            var positions = Normalize(d.Positions, classes, ref expectedCount);
            if (!expected.TryAdd(Key(d.Scope), new(d.Scope, positions)))
                throw new ArgumentException("Repeated account or logically duplicated allocation.");
        }
        if (expected.Values.Select(x => x.Scope.PortfolioId).Distinct(StringComparer.Ordinal).Count() != revisions.Count)
            throw new ArgumentException("Every active fictional portfolio must have declared account coverage.");
        foreach (var s in statements)
        {
            if (s is null || !Valid(s.Scope) || s.AsOf != asOf ||
                !expected.TryGetValue(Key(s.Scope), out var declaration) || declaration.Scope != s.Scope)
                throw new ArgumentException("Unexpected account, logical allocation or observation date.");
            var positions = Normalize(s.Positions, classes, ref observedCount);
            if (!observed.TryAdd(Key(s.Scope), new(s.Scope, s.AsOf, positions)))
                throw new ArgumentException("Repeated fictional position statement.");
        }

        var accounts = expected.Values.OrderBy(x => x.Scope.PortfolioId, StringComparer.Ordinal)
            .ThenBy(x => x.Scope.Currency, StringComparer.Ordinal).ThenBy(x => x.Scope.InstitutionId, StringComparer.Ordinal)
            .ThenBy(x => x.Scope.AccountId, StringComparer.Ordinal).Select(d =>
            {
                var left = d.Positions.ToDictionary(x => x.AssetId, StringComparer.Ordinal);
                var available = observed.TryGetValue(Key(d.Scope), out var statement);
                var right = (statement?.Positions ?? []).ToDictionary(x => x.AssetId, StringComparer.Ordinal);
                var rows = left.Keys.Union(right.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(id =>
                {
                    left.TryGetValue(id, out var l); right.TryGetValue(id, out var r);
                    var status = !available ? "STATEMENT_MISSING" : l is null ? "UNEXPECTED_POSITION" :
                        r is null ? "POSITION_MISSING" : l == r ? "RECONCILED" : "POSITION_MISMATCH";
                    return new PositionReview(id, l, r, status);
                }).ToArray();
                var status = !available ? "STATEMENT_MISSING" : rows.All(x => x.Status == "RECONCILED") ?
                    "RECONCILED" : "RECONCILIATION_REQUIRED";
                return new AccountReview(d.Scope, status, Array.AsReadOnly(rows));
            }).ToArray();

        var portfolios = accounts.GroupBy(x => (x.Scope.PortfolioId, x.Scope.Currency)).Select(group =>
        {
            var revision = revisions[group.Key.PortfolioId];
            var reconciled = group.Count(x => x.Status == "RECONCILED");
            var complete = reconciled == group.Count();
            var assets = group.SelectMany(x => x.Positions).GroupBy(x => x.AssetId, StringComparer.Ordinal)
                .OrderBy(x => x.Key, StringComparer.Ordinal).Select(asset =>
                {
                    var declared = asset.Select(x => x.Expected ?? x.Observed!).ToArray();
                    if (!complete) return new AssetRow(asset.Key, classes[asset.Key], null, null, null, null);
                    var basis = declared.Sum(x => x.CostBasisMinorUnits);
                    var marked = declared.Sum(x => x.MarkedMinorUnits);
                    return new AssetRow(asset.Key, classes[asset.Key], declared.Sum(x => x.Quantity), basis, marked, marked - basis);
                }).ToArray();
            var subtotals = assets.GroupBy(x => x.AssetClass, StringComparer.Ordinal).OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => {
                    long? basis = complete ? x.Sum(a => a.CostBasisMinorUnits!.Value) : null;
                    long? value = complete ? x.Sum(a => a.MarkedMinorUnits!.Value) : null;
                    return new ClassRow(x.Key, x.Count(), basis, value, value - basis);
                }).ToArray();
            long? cost = complete ? assets.Sum(x => x.CostBasisMinorUnits!.Value) : null;
            long? marked = complete ? assets.Sum(x => x.MarkedMinorUnits!.Value) : null;
            return new PortfolioRow(revision.Id, revision.Version, revision.Name, group.Key.Currency,
                group.Count(), reconciled, cost, marked, marked - cost, Array.AsReadOnly(assets), Array.AsReadOnly(subtotals));
        }).ToArray();

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_PORTFOLIO_POSITION_REVIEW_V1", AsOf = asOf, Accounts = accounts, Portfolios = portfolios
        })));
        return new(asOf, Array.AsReadOnly(accounts), Array.AsReadOnly(portfolios), digest);
    }

    private static IReadOnlyList<Position> Normalize(IReadOnlyList<Position> positions, Dictionary<string, string> classes, ref int count)
    {
        ArgumentNullException.ThrowIfNull(positions);
        if (positions.Count > MaxPositions - count) throw new ArgumentException("Fictional position limit exceeded.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<Position>();
        foreach (var p in positions)
        {
            if (p is null || !Synthetic(p.AssetId) || !seen.Add(p.AssetId) ||
                p.AssetClass is not ("EQUITY" or "FII" or "CRYPTO" or "ETF") ||
                p.Quantity <= 0 || p.Quantity > MaxMinorUnits || decimal.Round(p.Quantity, 8) != p.Quantity ||
                p.CostBasisMinorUnits is < 0 or > MaxMinorUnits || p.MarkedMinorUnits is < 0 or > MaxMinorUnits)
                throw new ArgumentException("Malformed or duplicate fictional position.");
            if (classes.TryGetValue(p.AssetId, out var prior) && prior != p.AssetClass)
                throw new ArgumentException("Inconsistent fictional asset classification.");
            classes[p.AssetId] = p.AssetClass;
            var quantity = decimal.Parse(p.Quantity.ToString("0.########", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            rows.Add(p with { Quantity = quantity });
            count++;
        }
        return Array.AsReadOnly(rows.OrderBy(x => x.AssetId, StringComparer.Ordinal).ToArray());
    }

    private static bool Valid(Account? scope) => scope is not null && Synthetic(scope.PortfolioId) &&
        Synthetic(scope.InstitutionId) && Synthetic(scope.AccountId) && scope.Currency is "BRL" or "USD" or "EUR";
    private static (string, string, string) Key(Account a) => (a.InstitutionId, a.AccountId, a.Currency);
    private static bool Synthetic(string? id) => id is { Length: > 6 and <= 64 } &&
        id.StartsWith("SYNTH_", StringComparison.Ordinal) &&
        id.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
}
