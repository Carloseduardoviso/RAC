using System.Collections;
using RAC.Application;
using Review = RAC.Application.RacSyntheticBatchQualityReconciliation;

namespace RAC.Tests;

public sealed class RacSyntheticBatchQualityBoundaryTests
{
    private const string Batch = "synthetic-batch-test";
    private const string RowId = "synthetic-row-a";
    private const string Key = "synthetic-key-a";
    private static readonly string Proof = new('A', 64);
    private static readonly string Zero = new('0', 64);
    private static readonly Review.Request Request = new(Batch, [RowId], true);
    private static readonly Review.SourceRow Row = new(Batch, RowId, Key, Proof);
    private static readonly Review.AcceptedRow Accepted = new(Batch, Key, Proof, [RowId]);

    [Fact]
    public void AggregateMembershipBudgetRejectsMultipleIndividuallyBoundedOutputLists()
    {
        var first = Accepted with { SourceRowIds = Enumerable.Range(0, 600)
            .Select(i => $"synthetic-row-{i}").ToArray() };
        var second = Accepted with { LogicalKey = "synthetic-key-b", SourceRowIds = Enumerable.Range(600, 600)
            .Select(i => $"synthetic-row-{i}").ToArray() };
        Assert.Equal(600, first.SourceRowIds.Count);
        Assert.Equal(600, second.SourceRowIds.Count);
        var exception = Assert.Throws<ArgumentException>(() =>
            Review.Evaluate(Request, [Row], [first, second], []));
        Assert.Equal("Invalid synthetic population dimensions.", exception.Message);
    }

    [Fact]
    public void ZeroPayloadDigestIsRejectedInEveryPopulation()
    {
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request, [Row with { PayloadSha256 = Zero }], [], []));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request, [Row], [Accepted with { PayloadSha256 = Zero }], []));
        Assert.Throws<ArgumentException>(() => Review.Evaluate(Request, [Row], [],
            [new(Batch, RowId, Key, Zero)]));
    }

    [Fact]
    public void PopulationCountDriftIsRejectedForOuterAndNestedSnapshots()
    {
        var outer = new CountDriftList<Review.SourceRow>(Row);
        var outerError = Assert.Throws<ArgumentException>(() => Review.Evaluate(Request, outer, [Accepted], []));
        Assert.Equal("Declared synthetic population changed.", outerError.Message);
        var nested = new CountDriftList<string>(RowId);
        var nestedError = Assert.Throws<ArgumentException>(() =>
            Review.Evaluate(Request, [Row], [Accepted with { SourceRowIds = nested }], []));
        Assert.Equal("Declared synthetic population changed.", nestedError.Message);
    }

    private sealed class CountDriftList<T>(T value) : IReadOnlyList<T>
    {
        private int _reads;
        public int Count => ++_reads == 1 ? 1 : 2;
        public T this[int index] => index == 0 ? value : throw new ArgumentOutOfRangeException(nameof(index));
        public IEnumerator<T> GetEnumerator() { yield return value; }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
