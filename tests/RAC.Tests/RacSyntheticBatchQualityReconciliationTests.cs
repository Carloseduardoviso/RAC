using System.Text.Json;
using RAC.Application;
using Review = RAC.Application.RacSyntheticBatchQualityReconciliation;

namespace RAC.Tests;

public sealed class RacSyntheticBatchQualityReconciliationTests
{
    private const string Batch = "synthetic-batch-1";
    private static readonly string A = new('A', 64), B = new('B', 64), C = new('C', 64), D = new('D', 64);
    private static readonly Review.SourceRow First = new(Batch, "synthetic-row-a1", "synthetic-key-a", A);
    private static readonly Review.SourceRow Duplicate = First with { RowId = "synthetic-row-a2" };
    private static readonly Review.SourceRow Conflict1 = new(Batch, "synthetic-row-b1", "synthetic-key-b", B);
    private static readonly Review.SourceRow Conflict2 = Conflict1 with { RowId = "synthetic-row-b2", PayloadSha256 = C };
    private static readonly Review.SourceRow Other = new(Batch, "synthetic-row-c1", "synthetic-key-c", D);
    private static readonly Review.SourceRow[] Source = [First, Duplicate, Conflict1, Conflict2, Other];
    private static readonly Review.Request Request = new(Batch, Source.Select(x => x.RowId).ToArray(), true);
    private static readonly Review.AcceptedRow AcceptedA = new(Batch, First.LogicalKey, A, [First.RowId, Duplicate.RowId]);
    private static readonly Review.AcceptedRow AcceptedC = new(Batch, Other.LogicalKey, D, [Other.RowId]);
    private static readonly Review.QuarantineReceipt Quarantine1 = new(Batch, Conflict1.RowId, Conflict1.LogicalKey, B);
    private static readonly Review.QuarantineReceipt Quarantine2 = new(Batch, Conflict2.RowId, Conflict2.LogicalKey, C);
    private static readonly Review.AcceptedRow[] Accepted = [AcceptedA, AcceptedC];
    private static readonly Review.QuarantineReceipt[] Quarantined = [Quarantine1, Quarantine2];

    private static Review.Result Build(IReadOnlyList<Review.SourceRow> input,
        IReadOnlyList<Review.AcceptedRow> output, IReadOnlyList<Review.QuarantineReceipt> quarantine) =>
        Review.Evaluate(Request, input, output, quarantine);

    private static void AssertNoAuthority(Review.Result result)
    {
        Assert.False(result.SourceAuthenticityVerified);
        Assert.False(result.PayloadContentVerified);
        Assert.False(result.DataQualityVerified);
        Assert.False(result.QuarantineExecutionVerified);
        Assert.False(result.AccessAuthorized);
        Assert.False(result.ExecutionAuthorized);
    }

    private static void AssertBlocked(Review.Result result)
    {
        Assert.Equal("INCOMPLETE_SYNTHETIC_BATCH_RECONCILIATION", result.Status);
        Assert.Equal(5, result.ExpectedSourceCount);
        Assert.Null(result.InputCount);
        Assert.Null(result.RetainedCount);
        Assert.Null(result.DuplicateCount);
        Assert.Null(result.QuarantinedCount);
        Assert.NotEmpty(result.Findings);
        AssertNoAuthority(result);
    }

    [Fact]
    public void DeclaredDedupAndQuarantineConserveEveryExpectedRowWithoutContentVerification()
    {
        var result = Build(Source, Accepted, Quarantined);
        Assert.Equal("SYNTHETIC_BATCH_RECONCILIATION_ONLY", result.Status);
        Assert.Equal(5, result.ExpectedSourceCount);
        Assert.Equal(5, result.InputCount);
        Assert.Equal(2, result.RetainedCount);
        Assert.Equal(1, result.DuplicateCount);
        Assert.Equal(2, result.QuarantinedCount);
        Assert.Equal(result.InputCount, result.RetainedCount + result.DuplicateCount + result.QuarantinedCount);
        Assert.Empty(result.Findings);
        AssertNoAuthority(result);
    }

    [Fact]
    public void MissingExtraAndDuplicateSourceRowsCannotQualifyCompleteRoster()
    {
        AssertBlocked(Build(Source.Skip(1).ToArray(), Accepted, Quarantined));
        AssertBlocked(Build(Source.Append(First with { RowId = "synthetic-row-extra" }).ToArray(), Accepted, Quarantined));
        AssertBlocked(Build(Source.Append(First).ToArray(), Accepted, Quarantined));
        AssertBlocked(Build(Source.Append(First with { PayloadSha256 = C }).ToArray(), Accepted, Quarantined));
    }

    [Fact]
    public void SameKeyDifferentHashesCannotBeChosenEvenIfOneHasDuplicateSupport()
    {
        var thirdConflict = Conflict2 with { RowId = "synthetic-row-b3" };
        var request = Request with { ExpectedSourceRowIds = [.. Request.ExpectedSourceRowIds, thirdConflict.RowId] };
        var attempted = Review.Evaluate(request, [.. Source, thirdConflict],
            [.. Accepted, new(Batch, Conflict2.LogicalKey, C, [Conflict2.RowId, thirdConflict.RowId])], [Quarantine1]);
        Assert.Equal("INCOMPLETE_SYNTHETIC_BATCH_RECONCILIATION", attempted.Status);
        Assert.Null(attempted.RetainedCount);
        Assert.Null(attempted.QuarantinedCount);
        AssertNoAuthority(attempted);
        var complete = Review.Evaluate(request, [.. Source, thirdConflict], Accepted,
            [.. Quarantined, new(Batch, thirdConflict.RowId, thirdConflict.LogicalKey, thirdConflict.PayloadSha256)]);
        Assert.Equal("SYNTHETIC_BATCH_RECONCILIATION_ONLY", complete.Status);
        Assert.Equal(6, complete.InputCount);
        Assert.Equal(2, complete.RetainedCount);
        Assert.Equal(1, complete.DuplicateCount);
        Assert.Equal(3, complete.QuarantinedCount);
    }

    [Fact]
    public void AcceptedOutputRequiresExactHashAndAllSourceLineageMembersOnce()
    {
        foreach (var changed in new[] { AcceptedA with { PayloadSha256 = C },
            AcceptedA with { SourceRowIds = [First.RowId] },
            AcceptedA with { SourceRowIds = [First.RowId, Duplicate.RowId, Duplicate.RowId] },
            AcceptedA with { SourceRowIds = [First.RowId, Other.RowId] } })
            AssertBlocked(Build(Source, [changed, AcceptedC], Quarantined));
        AssertBlocked(Build(Source, [AcceptedC], Quarantined));
        AssertBlocked(Build(Source, [.. Accepted, AcceptedA], Quarantined));
        AssertBlocked(Build(Source, [.. Accepted, new(Batch, "synthetic-key-extra", D, [Other.RowId])], Quarantined));
    }

    [Fact]
    public void QuarantineRequiresExactEveryConflictingRowAndNeverOverlapsAcceptedLineage()
    {
        AssertBlocked(Build(Source, Accepted, [Quarantine1]));
        AssertBlocked(Build(Source, Accepted, [Quarantine1, Quarantine2 with { PayloadSha256 = A }]));
        AssertBlocked(Build(Source, Accepted, [Quarantine1, Quarantine2 with { LogicalKey = First.LogicalKey }]));
        AssertBlocked(Build(Source, Accepted, [.. Quarantined, Quarantine1]));
        AssertBlocked(Build(Source, Accepted, [.. Quarantined, new(Batch, First.RowId, First.LogicalKey, First.PayloadSha256)]));
        AssertBlocked(Build(Source, [.. Accepted, new(Batch, Conflict1.LogicalKey, B, [Conflict1.RowId])], Quarantined));
    }

    [Fact]
    public void MatchingPayloadAcrossDifferentKeysDoesNotCoalesceDistinctLogicalRows()
    {
        var changed = Other with { PayloadSha256 = A };
        var result = Build([First, Duplicate, Conflict1, Conflict2, changed],
            [AcceptedA, AcceptedC with { PayloadSha256 = A }], Quarantined);
        Assert.Equal("SYNTHETIC_BATCH_RECONCILIATION_ONLY", result.Status);
        Assert.Equal(2, result.RetainedCount);
        Assert.Equal(1, result.DuplicateCount);
        Assert.Equal(2, result.QuarantinedCount);
        AssertNoAuthority(result);
    }

    [Fact]
    public void NonSyntheticMalformedAliasedAndUnboundedPopulationsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { SyntheticMode = false }, Source, Accepted, Quarantined));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { BatchId = "real-batch" }, Source, Accepted, Quarantined));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { ExpectedSourceRowIds = [] }, [], [], []));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { ExpectedSourceRowIds = [.. Request.ExpectedSourceRowIds, First.RowId] }, Source, Accepted, Quarantined));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { ExpectedSourceRowIds = [.. Request.ExpectedSourceRowIds, First.RowId.ToUpperInvariant()] }, Source, Accepted, Quarantined));
        Assert.Throws<ArgumentException>(() => Build([.. Source.Skip(1), First with { RowId = First.RowId.ToUpperInvariant() }], Accepted, Quarantined));
        Assert.Throws<ArgumentException>(() => Build([.. Source.Skip(1), First with { BatchId = "synthetic-other-batch" }], Accepted, Quarantined));
        Assert.Throws<ArgumentException>(() => Build([.. Source.Skip(1), First with { PayloadSha256 = "bad" }], Accepted, Quarantined));
        Assert.Throws<ArgumentException>(() => Build(Source, [AcceptedA with { LogicalKey = First.LogicalKey.ToUpperInvariant() }, AcceptedC], Quarantined));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request with { ExpectedSourceRowIds = Enumerable.Repeat(First.RowId, 1001).ToArray() }, [], [], []));
        Assert.Throws<ArgumentException>(() => Build(Enumerable.Repeat(First, 1001).ToArray(), [], []));
        Assert.Throws<ArgumentException>(() => Build(Source, Enumerable.Repeat(AcceptedA, 1001).ToArray(), []));
        Assert.Throws<ArgumentException>(() => Build(Source, Accepted, Enumerable.Repeat(Quarantine1, 1001).ToArray()));
        Assert.Throws<ArgumentException>(() => Build(Source, [AcceptedA with { SourceRowIds = Enumerable.Repeat(First.RowId, 1001).ToArray() }], Quarantined));
    }

    [Fact]
    public void CanonicalDigestBindsRosterObservedHashAndDispositionsWithoutRawMetadataProjection()
    {
        var original = Build(Source, Accepted, Quarantined);
        Assert.Equal(64, original.EvidenceSha256.Length);
        var reordered = Review.Evaluate(Request with { ExpectedSourceRowIds = Request.ExpectedSourceRowIds.Reverse().ToArray() },
            Source.Reverse().ToArray(), [AcceptedC, AcceptedA with { SourceRowIds = AcceptedA.SourceRowIds.Reverse().ToArray() }], Quarantined.Reverse().ToArray());
        Assert.Equal(original.EvidenceSha256, reordered.EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Build(Source, Accepted, [Quarantine1]).EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256, Build([.. Source.Skip(1), First with { PayloadSha256 = C }], Accepted, Quarantined).EvidenceSha256);
        foreach (var result in new[] { original, Build(Source, Accepted, [Quarantine1]) })
        {
            var json = JsonSerializer.Serialize(result);
            foreach (var raw in new[] { Batch, First.RowId, First.LogicalKey, Conflict1.RowId, A, B, C, D })
                Assert.DoesNotContain(raw, json, StringComparison.Ordinal);
            AssertNoAuthority(result);
        }
    }

    [Fact]
    public void AllConflictingInputsMayReconcileOnlyAsExplicitQuarantineWithoutRetainedRows()
    {
        var request = Request with { ExpectedSourceRowIds = [Conflict1.RowId, Conflict2.RowId] };
        var result = Review.Evaluate(request, [Conflict1, Conflict2], [], Quarantined);
        Assert.Equal("SYNTHETIC_BATCH_RECONCILIATION_ONLY", result.Status);
        Assert.Equal(2, result.InputCount);
        Assert.Equal(0, result.RetainedCount);
        Assert.Equal(0, result.DuplicateCount);
        Assert.Equal(2, result.QuarantinedCount);
        AssertNoAuthority(result);
    }
}
