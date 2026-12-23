using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Dimensionless accounting diagnostics for a fictional, predeclared roster.
/// No market data, security recommendation, allocation or authorization.
/// Evidence fingerprints are reproducible, not authenticated custody.</summary>
public static class RacFundamentalFactorResearch
{
    private const decimal MinPositiveDenominator = .01m;
    private static readonly string[] Codes =
    [
        "REVENUE_GROWTH", "NET_MARGIN", "OPERATING_CASHFLOW_MARGIN",
        "RETURN_ON_AVERAGE_BOOK_EQUITY", "CASH_CONVERSION",
        "DIVIDEND_GROWTH", "DIVIDEND_PAYOUT"
    ];

    public sealed record Metric(string Code, decimal? Value, string Status);
    public sealed record Row(RacInstrumentIdentity Identity, IReadOnlyList<Metric> Metrics,
        IReadOnlyList<string> PanelFindings);

    public sealed record Report(string Status, bool AllComparable, IReadOnlyList<Row> Rows,
        string PanelEvidenceSha256, string EvidenceSha256)
    {
        public int ExpectedCount => Rows.Count;
        public int ComputedMetricCount => Rows.Sum(r => r.Metrics.Count(m => m.Value.HasValue));
        public bool ValueEvaluated => false;
        public bool MarketPerformanceEvaluated => false;
        public bool RankingAuthorized => false;
        public bool PortfolioAllocationAuthorized => false;
        public bool TradingAuthorized => false;
        public bool ExecutionAuthorized => false;
        public bool PromotionAuthorized => false;
        public bool IndependentEvidenceAuthenticated => false;
    }

    public static Report Build(RacFundamentalPanelAudit.PanelRequest request,
        IReadOnlyList<RacInstrumentRevision> catalogRevisions,
        IReadOnlyList<RacFundamentalPanelAudit.StatementRevision> statements)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ExpectedUniverse is null || request.ExpectedUniverse.Count is < 1 or > 1000)
            throw new ArgumentException("Invalid fictional roster.", nameof(request));
        if (request.ExpectedUniverse.Any(x => x is null || x.Symbol is null ||
            x.Symbol.Length <= 5 || !x.Symbol.StartsWith("SYNTH", StringComparison.Ordinal)))
            throw new ArgumentException("Only fictional SYNTH roster identities are accepted.", nameof(request));

        var panel = RacFundamentalPanelAudit.Build(request, catalogRevisions, statements);
        var rows = panel.Rows.Select(r => new Row(r.Identity,
            Array.AsReadOnly(panel.AllComparable ? Compute(r) :
                Codes.Select(code => new Metric(code, null, "PANEL_INCOMPLETE")).ToArray()),
            Array.AsReadOnly(r.Findings.ToArray()))).ToArray();

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_FUNDAMENTAL_FACTOR_RESEARCH_V1",
            MinimumPositiveDenominator = Canonical(MinPositiveDenominator),
            PanelEvidenceSha256 = panel.EvidenceSha256,
            panel.AllComparable,
            Rows = rows.Select(r => new
            {
                r.Identity,
                Metrics = r.Metrics.Select(m => new { m.Code, Value = Canonical(m.Value), m.Status }),
                r.PanelFindings
            })
        })));
        return new(panel.AllComparable ? "DECLARED_FACTOR_DIAGNOSTICS" : "INCOMPLETE_PANEL_ABSTAIN",
            panel.AllComparable, Array.AsReadOnly(rows), panel.EvidenceSha256, digest);
    }

    private static Metric[] Compute(RacFundamentalPanelAudit.Row row)
    {
        // The reused audit guarantees both complete, comparable statements and bounded amounts.
        var c = row.Current!;
        var p = row.Prior!;
        var cRevenue = c.Revenue!.Value;
        var pRevenue = p.Revenue!.Value;
        var cIncome = c.NetIncome!.Value;
        var cCash = c.OperatingCashFlow!.Value;
        var cEquity = c.BookEquity!.Value;
        var pEquity = p.BookEquity!.Value;
        var cDividend = c.DividendsPaid!.Value;
        var pDividend = p.DividendsPaid!.Value;
        return
        [
            Ratio(Codes[0], cRevenue - pRevenue, pRevenue),
            Ratio(Codes[1], cIncome, cRevenue),
            Ratio(Codes[2], cCash, cRevenue),
            EquityRatio(cIncome, cEquity, pEquity),
            Ratio(Codes[4], cCash, cIncome),
            Ratio(Codes[5], cDividend - pDividend, pDividend),
            Ratio(Codes[6], cDividend, cIncome)
        ];
    }

    private static Metric EquityRatio(decimal income, decimal current, decimal prior)
    {
        var reason = DenominatorIssue(Math.Min(current, prior));
        return reason is null ? Ratio(Codes[3], income, (current + prior) / 2m)
            : new(Codes[3], null, reason);
    }

    private static Metric Ratio(string code, decimal numerator, decimal denominator)
    {
        var reason = DenominatorIssue(denominator);
        return reason is null ? new(code, numerator / denominator, "DECLARED_RATIO")
            : new(code, null, reason);
    }

    private static string? DenominatorIssue(decimal denominator) =>
        denominator <= 0m ? "DENOMINATOR_NONPOSITIVE" :
        denominator < MinPositiveDenominator ? "DENOMINATOR_SUBCENT" : null;

    private static string? Canonical(decimal? value) =>
        value?.ToString("G29", CultureInfo.InvariantCulture);
}
