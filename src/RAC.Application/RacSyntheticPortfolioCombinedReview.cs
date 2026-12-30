using System.Security.Cryptography;
using System.Text.Json;
using Positions = RAC.Application.RacSyntheticPortfolioPositionReview;

namespace RAC.Application;

/// <summary>Combines the closing cash and marked positions declared in a fictional exercise.
/// This is not a custody, valuation or financial authority check.</summary>
public static class RacSyntheticPortfolioCombinedReview
{
    public sealed record AccountRow(RacSyntheticPortfolioCashReview.ExpectedAccount Scope, string CashStatus, string PositionStatus);
    public sealed record PortfolioRow(string PortfolioId, int PortfolioVersion, string PortfolioName, string Currency,
        int ExpectedAccounts, int CashReconciledAccounts, int PositionReconciledAccounts,
        long? ClosingCashMinorUnits, long? PositionsMarkedMinorUnits, long? DeclaredCombinedMinorUnits);
    public sealed record Report(DateOnly AsOf, string CashSnapshotSha256, string CashReviewSha256,
        string PositionReviewSha256, IReadOnlyList<AccountRow> Accounts, IReadOnlyList<PortfolioRow> Portfolios,
        Positions.Report PositionReview, string EvidenceSha256)
    {
        public bool Complete => Accounts.Count > 0 && Accounts.All(x => x.CashStatus == "RECONCILED" && x.PositionStatus == "RECONCILED");
        public string Scope => "SYNTHETIC_ONLY";
        public bool TradingAuthorized => false;
        public bool TransferAuthorized => false;
        public bool CustodyVerified => false;
        public bool MarketPricesVerified => false;
    }

    public static Report Build(RacSyntheticPortfolioCashSnapshot cash,
        IReadOnlyList<Positions.Declaration> declarations, IReadOnlyList<Positions.Statement> statements)
    {
        ArgumentNullException.ThrowIfNull(cash);
        // Use the exact immutable registry history encapsulated in the restored cash snapshot.
        // The end date is the declared closing boundary; no intraday synchronization is inferred.
        var positions = Positions.Build(cash.RestoreRegistryForReview(), cash.Report.End, declarations, statements);
        var byAccount = positions.Accounts.ToDictionary(x => x.Scope);
        if (byAccount.Count != cash.Report.Accounts.Count ||
            cash.Report.Accounts.Any(x => !byAccount.ContainsKey(x.Scope)))
            throw new ArgumentException("Position account scope must exactly match the cash snapshot.");

        var accounts = cash.Report.Accounts.Select(x =>
            new AccountRow(x.Scope, x.Status, byAccount[x.Scope].Status)).ToArray();
        var byPortfolio = positions.Portfolios.ToDictionary(x => (x.PortfolioId, x.Currency));
        var rows = cash.Report.Portfolios.Select(c =>
        {
            var p = byPortfolio[(c.PortfolioId, c.Currency)];
            if (p.PortfolioVersion != c.PortfolioVersion || p.PortfolioName != c.PortfolioName ||
                p.ExpectedAccounts != c.ExpectedAccounts)
                throw new InvalidDataException("Fictional portfolio revision or coverage differs.");
            var combined = c.ClosingMinorUnits.HasValue && p.MarkedMinorUnits.HasValue
                ? checked(c.ClosingMinorUnits + p.MarkedMinorUnits) : null;
            return new PortfolioRow(c.PortfolioId, c.PortfolioVersion, c.PortfolioName, c.Currency,
                c.ExpectedAccounts, c.ReconciledAccounts, p.ReconciledAccounts,
                c.ClosingMinorUnits, p.MarkedMinorUnits, combined);
        }).ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_PORTFOLIO_COMBINED_REVIEW_V1", AsOf = cash.Report.End,
            CashSnapshotSha256 = cash.SnapshotSha256, CashReviewSha256 = cash.Report.EvidenceSha256,
            PositionReviewSha256 = positions.EvidenceSha256, Accounts = accounts, Portfolios = rows
        })));
        return new(cash.Report.End, cash.SnapshotSha256, cash.Report.EvidenceSha256, positions.EvidenceSha256,
            Array.AsReadOnly(accounts), Array.AsReadOnly(rows), positions, digest);
    }

    public static void ExportJson(Stream destination, RacSyntheticPortfolioCashSnapshot cash,
        IReadOnlyList<Positions.Declaration> declarations, IReadOnlyList<Positions.Statement> statements)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite || !destination.CanSeek || destination.Position != 0 || destination.Length != 0)
            throw new ArgumentException("Use a new empty seekable stream.", nameof(destination));
        var report = Build(cash, declarations, statements);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Schema = "RAC_SYNTHETIC_PORTFOLIO_COMBINED_EXPORT_V1", Report = report });
        if (bytes.Length > 8 * 1024 * 1024) throw new InvalidDataException("Fictional report exceeds export limit.");
        destination.Write(bytes);
    }
}
