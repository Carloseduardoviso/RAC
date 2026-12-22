using RAC.Application;
using static RAC.Application.RacFundamentalPanelAudit;

namespace RAC.Tests;

public sealed class RacFundamentalPanelAuditTests
{
    private static readonly DateTimeOffset Cutoff = new(2026, 6, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly CurrentYear = new(2025, 12, 31);
    private static readonly DateOnly PriorYear = new(2024, 12, 31);
    private static readonly string Proof = new('A', 64);
    private static readonly RacInstrumentIdentity A = new("B3", "SYNTHA3", RacAssetClass.Equity, "BRL", null);
    private static readonly RacInstrumentIdentity B = new("B3", "SYNTHB3", RacAssetClass.Equity, "BRL", null);
    private static readonly PanelRequest Request = new(Cutoff, Cutoff.AddDays(-150), CurrentYear,
        TimeSpan.FromDays(30), 540, [A, B]);
    private static RacInstrumentRevision Instrument(RacInstrumentIdentity identity) =>
        new(identity, 1, "fixture_catalog", Proof, Cutoff.AddDays(-2), Cutoff.AddDays(-1),
            Cutoff.AddDays(-20), null, "fixture_calendar", 2, 0, .01m, 1m, 2);

    private static StatementRevision Statement(RacInstrumentIdentity id, DateOnly end, int version = 1)
    {
        var published = new DateTimeOffset(end.AddDays(60).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return new(id, end.AddYears(-1).AddDays(1), end, version, "fixture_filing", Proof, published, published.AddDays(1),
            "BRL", MonetaryScale.Units, AccountingBasis.IfrsConsolidated,
            100m, -5m, 40m, 10m, 0m);
    }

    private static StatementRevision[] Complete =>
        [Statement(A, CurrentYear), Statement(A, PriorYear), Statement(B, CurrentYear), Statement(B, PriorYear)];

    [Fact]
    public void ComparablePanelPreservesZeroAndNegativeDataNeverRankingOrTrading()
    {
        var report = Build(Request, [Instrument(A), Instrument(B)], Complete);
        Assert.Equal(2, report.ExpectedCount);
        Assert.Equal(2, report.ComparableCount);
        Assert.True(report.AllComparable);
        Assert.Equal("DATA_COMPARABLE", report.Status);
        Assert.Equal(64, report.EvidenceSha256.Length);
        Assert.All(report.Rows, row =>
        {
            Assert.True(row.Comparable);
            Assert.Empty(row.Findings);
            Assert.Equal(0m, row.Current!.DividendsPaid);
            Assert.Equal(-5m, row.Current.NetIncome);
            Assert.Equal(PriorYear, row.Prior!.FiscalYearEnd);
        });
        Assert.False(report.TradingAuthorized);
        Assert.False(report.PromotionAuthorized);
        Assert.False(report.ExecutionAuthorized);
    }

    [Fact]
    public void FutureAvailableAmendmentIsInvisibleToHistoricalFingerprintAndValues()
    {
        var originals = Complete;
        var future = Statement(A, CurrentYear, 99) with
        {
            PublishedUtc = Cutoff.AddDays(-1), AvailableUtc = Cutoff.AddSeconds(1),
            NetIncome = 100000m, Currency = "invalid-future"
        };
        var early = Build(Request, [Instrument(A), Instrument(B)], originals);
        var laterLoaded = Build(Request, [Instrument(A), Instrument(B)], [.. originals, future]);
        Assert.Equal(early.EvidenceSha256, laterLoaded.EvidenceSha256);
        Assert.Equal(1, Assert.Single(laterLoaded.Rows, x => x.Identity == A).Current!.Revision);
        Assert.Equal(-5m, Assert.Single(laterLoaded.Rows, x => x.Identity == A).Current!.NetIncome);
    }

    [Fact]
    public void KnownAmendmentSupersedesEarlierVersionWithoutDependingOnInputOrder()
    {
        var old = Statement(A, CurrentYear);
        var amended = old with { Revision = 2, PublishedUtc = old.PublishedUtc.AddDays(10),
            AvailableUtc = old.AvailableUtc.AddDays(10), NetIncome = 7m };
        var rows = Complete.Append(amended).ToArray();
        var one = Build(Request, [Instrument(A), Instrument(B)], rows);
        var two = Build(Request with { ExpectedUniverse = [B, A] }, [Instrument(B), Instrument(A)],
            rows.Reverse().ToArray());
        Assert.Equal(one.EvidenceSha256, two.EvidenceSha256);
        Assert.Equal(2, Assert.Single(one.Rows, x => x.Identity == A).Current!.Revision);
        Assert.Equal(7m, Assert.Single(one.Rows, x => x.Identity == A).Current!.NetIncome);
        Assert.NotEqual(Build(Request, [Instrument(A), Instrument(B)], Complete).EvidenceSha256, one.EvidenceSha256);
    }

    [Fact]
    public void CutoffIsInclusiveAndEquivalentUtcOffsetsHaveSameFingerprint()
    {
        var old = Statement(A, CurrentYear);
        var correction = old with { Revision = 2, PublishedUtc = Cutoff.AddDays(-1),
            AvailableUtc = Cutoff, NetIncome = 7m };
        var normalized = Build(Request, [Instrument(A), Instrument(B)], [.. Complete, correction]);
        var offset = TimeSpan.FromHours(-4);
        var alternate = Build(Request with { AsOfUtc = Cutoff.ToOffset(offset) },
            [Instrument(A), Instrument(B)], [.. Complete, correction with
            {
                AvailableUtc = correction.AvailableUtc.ToOffset(offset),
                PublishedUtc = correction.PublishedUtc.ToOffset(offset),
                NetIncome = 7.00m
            }]);
        Assert.Equal(normalized.EvidenceSha256, alternate.EvidenceSha256);
        Assert.Equal(2, Assert.Single(alternate.Rows, x => x.Identity == A).Current!.Revision);
    }
    [Fact]
    public void MissingListingAndFilingRemainInExpectedDenominator()
    {
        var report = Build(Request, [Instrument(A)], [Statement(A, CurrentYear), Statement(A, PriorYear)]);
        Assert.Equal(2, report.ExpectedCount);
        Assert.Equal(1, report.ComparableCount);
        Assert.False(report.AllComparable);
        var missing = Assert.Single(report.Rows, x => x.Identity == B);
        Assert.Null(missing.Current);
        Assert.Null(missing.Prior);
        Assert.False(missing.Comparable);
        Assert.Contains("CATALOG_EVIDENCE_MISSING", missing.Findings);
        Assert.Contains("CURRENT_FILING_MISSING", missing.Findings);
        Assert.Contains("PRIOR_FILING_MISSING", missing.Findings);
        Assert.False(report.TradingAuthorized);
    }

    [Fact]
    public void KnownConflictCannotChooseAConstructedFinancialValue()
    {
        var conflict = Statement(A, CurrentYear) with { NetIncome = 99m };
        var report = Build(Request, [Instrument(A), Instrument(B)], [.. Complete, conflict]);
        var row = Assert.Single(report.Rows, x => x.Identity == A);
        Assert.Null(row.Current);
        Assert.False(row.Comparable);
        Assert.Contains("CURRENT_CONFLICTING_REVISION", row.Findings);
        Assert.Equal(1, report.ComparableCount);
    }

    [Fact]
    public void InvalidRevisionChronologyBlocksLatestSelection()
    {
        var old = Statement(A, CurrentYear);
        var outOfOrder = old with { Revision = 2, PublishedUtc = old.PublishedUtc.AddDays(-2),
            AvailableUtc = old.AvailableUtc.AddDays(-2) };
        var report = Build(Request, [Instrument(A), Instrument(B)], [.. Complete, outOfOrder]);
        var row = Assert.Single(report.Rows, x => x.Identity == A);
        Assert.Null(row.Current);
        Assert.Contains("CURRENT_REVISION_CHRONOLOGY_INVALID", row.Findings);
        Assert.False(row.Comparable);
    }

    [Fact]
    public void MissingFieldCurrencyScaleAndAccountingBasisPreventComparabilityWithoutImputation()
    {
        var incomplete = Statement(A, CurrentYear) with { DividendsPaid = null, Currency = "USD" };
        var incompatible = Statement(A, PriorYear) with { Scale = MonetaryScale.Thousands,
            Basis = AccountingBasis.IfrsStandalone };
        var report = Build(Request, [Instrument(A), Instrument(B)],
            [incomplete, incompatible, Statement(B, CurrentYear), Statement(B, PriorYear)]);
        var row = Assert.Single(report.Rows, x => x.Identity == A);
        Assert.False(row.Comparable);
        Assert.Null(row.Current!.DividendsPaid);
        Assert.Contains("CURRENT_MISSING_FIELDS", row.Findings);
        Assert.Contains("CURRENT_CURRENCY_NOT_COMPARABLE", row.Findings);
        Assert.Contains("PRIOR_SCALE_NOT_COMPARABLE", row.Findings);
        Assert.Contains("PRIOR_ACCOUNTING_BASIS_NOT_COMPARABLE", row.Findings);
    }

    [Fact]
    public void StaleFiscalPeriodAndCatalogBlockComparability()
    {
        var report = Build(Request with { MaxFiscalAgeDays = 100 }, [Instrument(A), Instrument(B)], Complete);
        Assert.Equal(0, report.ComparableCount);
        Assert.All(report.Rows, x => Assert.Contains("FISCAL_PERIOD_STALE", x.Findings));
        var stale = Instrument(A) with { ObservedUtc = Cutoff.AddDays(-40), AvailableUtc = Cutoff.AddDays(-39) };
        var staleCatalog = Build(Request, [stale, Instrument(B)], Complete);
        Assert.Contains("CATALOG_EVIDENCE_MISSING", Assert.Single(staleCatalog.Rows, x => x.Identity == A).Findings);
    }

    [Fact]
    public void MalformedKnownEvidenceAndRetrospectiveUniverseAreRejected()
    {
        var good = Statement(A, CurrentYear);
        StatementRevision[] invalid =
        [
            good with { PublishedUtc = good.AvailableUtc.AddSeconds(1) },
            good with { PublishedUtc = new DateTimeOffset(CurrentYear.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) },
            good with { FiscalYearEnd = new(2025, 9, 30) },
            good with { FiscalYearStart = new(2025, 10, 1) },
            good with { SourceEvidenceSha256 = "invalid" },
            good with { Revision = 0 },
            good with { Identity = new("B3", "SYNTHX3", RacAssetClass.Equity, "BRL", null) },
            good with { Revenue = -1m }
        ];
        foreach (var row in invalid)
            Assert.Throws<ArgumentException>(() => Build(Request, [Instrument(A), Instrument(B)], [row]));
        Assert.Throws<ArgumentException>(() => Build(Request with { UniverseDeclaredUtc = Cutoff.AddSeconds(1) },
            [Instrument(A), Instrument(B)], Complete));
        Assert.Throws<ArgumentException>(() => Build(Request with { ExpectedUniverse = [A, A] },
            [Instrument(A), Instrument(B)], Complete));
    }

    [Fact]
    public void DuplicateExactInputIsIdempotentButKnownAmendmentNullCannotBorrowOldField()
    {
        var baseline = Build(Request, [Instrument(A), Instrument(B)], Complete);
        var duplicate = Build(Request, [Instrument(A), Instrument(B)], [.. Complete, Complete[0]]);
        Assert.Equal(baseline.EvidenceSha256, duplicate.EvidenceSha256);
        var old = Statement(A, CurrentYear);
        var amended = old with { Revision = 2, PublishedUtc = old.PublishedUtc.AddDays(10),
            AvailableUtc = old.AvailableUtc.AddDays(10), BookEquity = null };
        var report = Build(Request, [Instrument(A), Instrument(B)], [.. Complete, amended]);
        var row = Assert.Single(report.Rows, x => x.Identity == A);
        Assert.Null(row.Current!.BookEquity);
        Assert.Contains("CURRENT_MISSING_FIELDS", row.Findings);
        Assert.False(row.Comparable);
    }
}
