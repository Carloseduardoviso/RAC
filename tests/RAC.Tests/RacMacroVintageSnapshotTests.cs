using RAC.Application;
using static RAC.Application.RacMacroVintageSnapshot;

namespace RAC.Tests;

public sealed class RacMacroVintageSnapshotTests
{
    private static readonly Series Key = new("synthetic-cpi", "br", "INFLATION", "PERCENT", "MONTHLY", "NSA", "synthetic-source");
    private static readonly DateOnly Jan = new(2026, 1, 1);
    private static readonly DateOnly Feb = new(2026, 2, 1);
    private static readonly DateTimeOffset AsOf = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Requirement Required = new(Key, Jan, 2);
    private static DateTimeOffset Utc(int month, int day) => new(2026, month, day, 0, 0, 0, TimeSpan.Zero);
    private static Vintage Row(DateOnly period, int revision, decimal value, DateTimeOffset publication, DateTimeOffset available) =>
        new(Key, period, revision, value, publication, available, new string((char)('A' + revision - 1), 64));
    private static readonly Vintage January = Row(Jan, 1, 1.2m, Utc(2, 5), Utc(2, 6));
    private static readonly Vintage February = Row(Feb, 1, -.2m, Utc(3, 5), Utc(3, 6));
    private static readonly Vintage LateRevision = Row(Jan, 2, 1.4m, Utc(3, 20), Utc(4, 5));

    [Fact]
    public void UsesAvailabilityNotPublicationAndFutureRevisionsDoNotLeakIntoHistoricalDigest()
    {
        var prior = Build([Required], [January, February], AsOf);
        var extended = Build([Required], [LateRevision, February, January], AsOf);
        var futureInvalid = Build([Required], [January, February, LateRevision with { SourceSha256 = "invalid" }], AsOf);
        Assert.Equal("DECLARED_POINT_IN_TIME_ONLY", prior.Status);
        Assert.True(prior.Complete);
        Assert.Equal(prior.EvidenceSha256, extended.EvidenceSha256);
        Assert.Equal(prior.EvidenceSha256, futureInvalid.EvidenceSha256);
        Assert.Equal(prior.Values.ToArray(), extended.Values.ToArray());
        Assert.Equal(1.2m, Assert.Single(prior.Values, x => x.PeriodStart == Jan).Value);
        var later = Build([Required], [January, February, LateRevision], Utc(4, 6));
        Assert.Equal(1.4m, Assert.Single(later.Values, x => x.PeriodStart == Jan).Value);
        Assert.NotEqual(prior.EvidenceSha256, later.EvidenceSha256);
        Assert.False(later.TradingAuthorized);
        Assert.False(later.RecommendationProvided);
        Assert.False(later.IndependentEvidenceAuthenticated);
        Assert.False(later.AlertAuthorized);
    }

    [Fact]
    public void RejectsGapsAndConflictsWithoutEmittingPartialNumericalDataset()
    {
        var missing = Build([Required], [January], AsOf);
        Assert.False(missing.Complete);
        Assert.Contains(missing.Findings, x => x.StartsWith("MISSING_PERIOD:"));
        Assert.Empty(missing.Values);
        var missingHistory = Build([Required], [February, LateRevision], Utc(4, 6));
        Assert.Contains(missingHistory.Findings, x => x.StartsWith("REVISION_GAP:"));
        Assert.Empty(missingHistory.Values);
        var conflict = Build([Required], [January, February, January with { Value = 8m }], AsOf);
        Assert.Contains(conflict.Findings, x => x.StartsWith("CONFLICTING_REVISION:"));
        Assert.Empty(conflict.Values);
        var order = Build([Required], [January, February,
            LateRevision with { PublishedUtc = Utc(2, 4), AvailableUtc = Utc(2, 7) }], AsOf);
        Assert.Contains(order.Findings, x => x.StartsWith("NON_MONOTONIC_REVISION:"));
        Assert.Empty(order.Values);
    }

    [Fact]
    public void RejectsUnitAndSourceMismatchAndImpossibleReleaseChronology()
    {
        var mixed = Build([Required], [January, February with { Series = Key with { Unit = "INDEX" } }], AsOf);
        Assert.Contains(mixed.Findings, x => x.StartsWith("SERIES_METADATA_MISMATCH:"));
        Assert.Empty(mixed.Values);
        var wrongSource = Build([Required], [January, February with { Series = Key with { SourceId = "other" } }], AsOf);
        Assert.Contains(wrongSource.Findings, x => x.StartsWith("SERIES_METADATA_MISMATCH:"));
        Assert.Throws<ArgumentException>(() => Build([Required], [January with { PublishedUtc = Utc(1, 31) }, February], AsOf));
        Assert.Throws<ArgumentException>(() => Build([Required], [January with { AvailableUtc = Utc(2, 4) }, February], AsOf));
        Assert.Throws<ArgumentException>(() => Build([Required], [January with { SourceSha256 = "bad" }, February], AsOf));
        Assert.Throws<ArgumentException>(() => Build([Required with { StartPeriod = Jan.AddDays(1) }], [January, February], AsOf));
    }

    [Fact]
    public void CanonicalizesIdenticalEvidenceAndAllowsExplicitQuarterlyPeriods()
    {
        var first = Build([Required], [January, February], AsOf);
        var duplicate = Build([Required], [February, January with { Value = 1.200m,
            PublishedUtc = January.PublishedUtc.ToOffset(TimeSpan.FromHours(-4)) }, January], AsOf);
        Assert.Equal(first.EvidenceSha256, duplicate.EvidenceSha256);
        Assert.Equal(first.Values.ToArray(), duplicate.Values.ToArray());
        var quarterKey = Key with { Id = "synthetic-gdp", Indicator = "ACTIVITY", Unit = "INDEX", Frequency = "QUARTERLY" };
        var quarterly = Build([new Requirement(quarterKey, Jan, 1)],
            [Row(Jan, 1, 100m, Utc(4, 5), Utc(4, 6)) with { Series = quarterKey }], Utc(4, 7));
        Assert.True(quarterly.Complete);
        Assert.Equal(100m, Assert.Single(quarterly.Values).Value);
        Assert.Throws<ArgumentException>(() => Build([new Requirement(quarterKey, Feb, 1)], [], AsOf));
    }
}
