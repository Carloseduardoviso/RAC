using System.Security.Cryptography;
using System.Text.Json;
using Audit = RAC.Application.RacPatrimonialCashFlowAudit;

namespace RAC.Application;

/// <summary>
/// Read-only review of declared fictional cash statements against a logical portfolio catalogue.
/// Does not make financial decisions, assert custody, reconcile real brokers or authorize orders.
/// </summary>
public static class RacSyntheticPortfolioCashReview
{
    private const int MaxAccounts = 100;

    public sealed record ExpectedAccount(string PortfolioId, string InstitutionId, string AccountId, string Currency);
    public sealed record AccountReview(ExpectedAccount Scope, string Status, long? DifferenceMinorUnits,
        string? EvidenceSha256, IReadOnlyList<string> Findings);
    public sealed record PortfolioRow(string PortfolioId, int PortfolioVersion, string PortfolioName, string Currency,
        int ExpectedAccounts, int ReconciledAccounts, long? OpeningMinorUnits, long? ClosingMinorUnits,
        long? ContributionsMinorUnits, long? WithdrawalsMinorUnits, long? DividendsMinorUnits,
        long? OtherIncomeMinorUnits, long? ExpensesMinorUnits, long? FeesMinorUnits);
    public sealed record Report(DateOnly Start, DateOnly End, IReadOnlyList<AccountReview> Accounts,
        IReadOnlyList<PortfolioRow> Portfolios, string EvidenceSha256)
    {
        public bool Complete => Accounts.Count > 0 && Accounts.All(x => x.Status == "RECONCILED");
        public bool TradingAuthorized => false;
        public bool TransferAuthorized => false;
        public bool CustodyVerified => false;
        public string Scope => "SYNTHETIC_ONLY";
    }

    public static Report Build(RacSyntheticPortfolioRegistry registry, DateOnly start, DateOnly end,
        IReadOnlyList<ExpectedAccount> expectedAccounts, IReadOnlyList<string> statementFixtures)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(expectedAccounts);
        ArgumentNullException.ThrowIfNull(statementFixtures);
        if (start == default || start >= end || end.DayNumber - start.DayNumber > 366 ||
            expectedAccounts.Count is < 1 or > MaxAccounts || statementFixtures.Count > MaxAccounts)
            throw new ArgumentException("Invalid fictional portfolio review scope.");

        var expected = expectedAccounts.ToArray();
        var fixtures = statementFixtures.ToArray();
        if (expected.Length is < 1 or > MaxAccounts || fixtures.Length > MaxAccounts ||
            expected.Any(x => x is null || !Synthetic(x.PortfolioId) || !Synthetic(x.InstitutionId) ||
                !Synthetic(x.AccountId) || x.Currency is not ("BRL" or "USD" or "EUR")))
            throw new ArgumentException("Malformed declared fictional accounts.");
        var revisions = registry.List().ToDictionary(x => x.Id, StringComparer.Ordinal);
        if (expected.Select(x => x.PortfolioId).Distinct(StringComparer.Ordinal).Count() != revisions.Count ||
            expected.Any(x => !revisions.ContainsKey(x.PortfolioId)) ||
            expected.Select(Key).Distinct().Count() != expected.Length)
            throw new ArgumentException("Portfolio coverage must be complete with unique declared accounts.");

        expected = expected.OrderBy(x => x.PortfolioId, StringComparer.Ordinal)
            .ThenBy(x => x.Currency, StringComparer.Ordinal).ThenBy(x => x.InstitutionId, StringComparer.Ordinal)
            .ThenBy(x => x.AccountId, StringComparer.Ordinal).ToArray();
        var scope = expected.Select(Key).ToHashSet();
        var audits = new Dictionary<(string Institution, string Account, string Currency), Audit.Report>();
        foreach (var fixture in fixtures)
        {
            var report = RacSyntheticStatementImport.Evaluate(fixture);
            var account = report.Accounts.Single().Account;
            var key = (account.InstitutionId.ToUpperInvariant(), account.AccountId.ToUpperInvariant(), account.Currency);
            if (report.StartUtc != new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)) ||
                report.EndUtc != new DateTimeOffset(end.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)) ||
                !scope.Contains(key) || !audits.TryAdd(key, report))
                throw new ArgumentException("Duplicate, unexpected or wrong-period fictional statement.");
        }

        var accounts = expected.Select(e =>
        {
            if (!audits.TryGetValue(Key(e), out var report))
                return new AccountReview(e, "MISSING", null, null, Array.AsReadOnly(new[] { "STATEMENT_MISSING" }));
            return new AccountReview(e, report.Reconciled ? "RECONCILED" : "RECONCILIATION_REQUIRED",
                report.Accounts.Single().DifferenceMinorUnits, report.EvidenceSha256, report.Accounts.Single().Findings);
        }).ToArray();
        var portfolios = accounts.GroupBy(x => (x.Scope.PortfolioId, x.Scope.Currency)).Select(group =>
        {
            var revision = revisions[group.Key.PortfolioId];
            var reconciled = group.Count(x => x.Status == "RECONCILED");
            if (reconciled != group.Count())
                return new PortfolioRow(revision.Id, revision.Version, revision.Name, group.Key.Currency,
                    group.Count(), reconciled, null, null, null, null, null, null, null, null);
            var totals = group.Select(x => audits[Key(x.Scope)].Currencies.Single()).ToArray();
            return new PortfolioRow(revision.Id, revision.Version, revision.Name, group.Key.Currency,
                group.Count(), reconciled, totals.Sum(x => x.OpeningMinorUnits), totals.Sum(x => x.ClosingMinorUnits),
                totals.Sum(x => x.ContributionsMinorUnits), totals.Sum(x => x.WithdrawalsMinorUnits),
                totals.Sum(x => x.DividendsMinorUnits), totals.Sum(x => x.OtherIncomeMinorUnits),
                totals.Sum(x => x.ExpensesMinorUnits), totals.Sum(x => x.FeesMinorUnits));
        }).ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_PORTFOLIO_CASH_REVIEW_V1",
            Start = start,
            End = end,
            Accounts = accounts,
            Portfolios = portfolios
        })));
        return new(start, end, Array.AsReadOnly(accounts), Array.AsReadOnly(portfolios), digest);
    }

    /// <summary>Exports a fresh fictional review to a new stream; never modifies the registry.</summary>
    public static void ExportJson(Stream destination, RacSyntheticPortfolioRegistry registry, DateOnly start,
        DateOnly end, IReadOnlyList<ExpectedAccount> expectedAccounts, IReadOnlyList<string> statementFixtures)
    {
        ValidateExportDestination(destination);
        WriteReportJson(destination,Build(registry,start,end,expectedAccounts,statementFixtures));
    }

    // Only the existing builder or its canonical snapshot replay supplies this report.
    internal static void WriteReportJson(Stream destination,Report report)
    {
        ValidateExportDestination(destination);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_PORTFOLIO_CASH_EXPORT_V1",
            Report = report
        });
        destination.Write(bytes);
    }

    private static void ValidateExportDestination(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||!destination.CanSeek||destination.Position!=0||destination.Length!=0)
            throw new ArgumentException("Use a new, empty, seekable stream.",nameof(destination));
    }

    private static (string Institution, string Account, string Currency) Key(ExpectedAccount account) =>
        (account.InstitutionId, account.AccountId, account.Currency);

    private static bool Synthetic(string? value) => value is { Length: > 6 and <= 64 } &&
        value.StartsWith("SYNTH_", StringComparison.Ordinal) &&
        value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
}