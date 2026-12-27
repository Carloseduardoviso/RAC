using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Metadata-only reconciliation of explicitly fictional batch populations.
/// Equal declared digests are not verified content equality. This audit does
/// not read, transform, retain, quarantine, delete or publish any actual row.
/// </summary>
public static class RacSyntheticBatchQualityReconciliation
{
    private const int MaxRows = 1000;

    public sealed record Request(string BatchId, IReadOnlyList<string> ExpectedSourceRowIds, bool SyntheticMode);
    public sealed record SourceRow(string BatchId, string RowId, string LogicalKey, string PayloadSha256);
    public sealed record AcceptedRow(string BatchId, string LogicalKey, string PayloadSha256,
        IReadOnlyList<string> SourceRowIds);
    public sealed record QuarantineReceipt(string BatchId, string SourceRowId, string LogicalKey,
        string PayloadSha256);
    public sealed record Result(string Status, int ExpectedSourceCount, int? InputCount, int? RetainedCount,
        int? DuplicateCount, int? QuarantinedCount, IReadOnlyList<string> Findings, string EvidenceSha256)
    {
        public bool SourceAuthenticityVerified => false;
        public bool PayloadContentVerified => false;
        public bool DataQualityVerified => false;
        public bool QuarantineExecutionVerified => false;
        public bool AccessAuthorized => false;
        public bool ExecutionAuthorized => false;
    }

    public static Result Evaluate(Request request, IReadOnlyList<SourceRow> input,
        IReadOnlyList<AcceptedRow> output, IReadOnlyList<QuarantineReceipt> quarantine)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ExpectedSourceRowIds is null || input is null || output is null || quarantine is null)
            throw new ArgumentException("Missing declared synthetic batch population.");
        var expected = Snapshot(request.ExpectedSourceRowIds, 1, MaxRows);
        var source = Snapshot(input, 0, MaxRows);
        var accepted = Snapshot(output, 0, MaxRows);
        var receipts = Snapshot(quarantine, 0, MaxRows);
        if (!request.SyntheticMode || !Id(request.BatchId, "synthetic-batch-") ||
            expected.Any(x => !Id(x, "synthetic-row-")) ||
            expected.Distinct(StringComparer.Ordinal).Count() != expected.Length ||
            source.Any(x => x is null || x.BatchId != request.BatchId ||
                !Id(x.RowId, "synthetic-row-") || !Id(x.LogicalKey, "synthetic-key-") || !Digest(x.PayloadSha256)) ||
            receipts.Any(x => x is null || x.BatchId != request.BatchId ||
                !Id(x.SourceRowId, "synthetic-row-") || !Id(x.LogicalKey, "synthetic-key-") || !Digest(x.PayloadSha256)))
            throw new ArgumentException("Invalid synthetic batch scope or metadata.");

        // Aggregate nested membership budget is shared across all output rows;
        // no 1000 x 1000 materialization. A complete reconciliation has at most
        // one accepted lineage membership per declared input row.
        var canonicalAccepted = new List<AcceptedRow>(accepted.Length);
        var remaining = MaxRows;
        foreach (var row in accepted)
        {
            if (row is null || row.BatchId != request.BatchId || !Id(row.LogicalKey, "synthetic-key-") ||
                !Digest(row.PayloadSha256) || row.SourceRowIds is null)
                throw new ArgumentException("Invalid synthetic output metadata.");
            var lineage = Snapshot(row.SourceRowIds, 0, remaining);
            remaining -= lineage.Length;
            if (lineage.Any(x => !Id(x, "synthetic-row-")))
                throw new ArgumentException("Invalid synthetic lineage metadata.");
            canonicalAccepted.Add(row with
            {
                SourceRowIds = Array.AsReadOnly(lineage.Order(StringComparer.Ordinal).ToArray())
            });
        }

        expected = expected.Order(StringComparer.Ordinal).ToArray();
        var orderedInput = source.OrderBy(x => x.RowId, StringComparer.Ordinal)
            .ThenBy(x => x.LogicalKey, StringComparer.Ordinal)
            .ThenBy(x => x.PayloadSha256, StringComparer.Ordinal).ToArray();
        var orderedOutput = canonicalAccepted.OrderBy(x => x.LogicalKey, StringComparer.Ordinal)
            .ThenBy(x => x.PayloadSha256, StringComparer.Ordinal)
            .ThenBy(x => string.Join("|", x.SourceRowIds), StringComparer.Ordinal).ToArray();
        var orderedQuarantine = receipts.OrderBy(x => x.SourceRowId, StringComparer.Ordinal)
            .ThenBy(x => x.LogicalKey, StringComparer.Ordinal)
            .ThenBy(x => x.PayloadSha256, StringComparer.Ordinal).ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_BATCH_QUALITY_V1", request.BatchId, request.SyntheticMode,
            ExpectedSourceRowIds = expected, Source = orderedInput, Accepted = orderedOutput,
            Quarantined = orderedQuarantine
        })));
        var findings = new SortedSet<string>(StringComparer.Ordinal);
        Result Block() => new("INCOMPLETE_SYNTHETIC_BATCH_RECONCILIATION", expected.Length,
            null, null, null, null, Array.AsReadOnly(findings.ToArray()), digest);

        if (!expected.ToHashSet(StringComparer.Ordinal).SetEquals(orderedInput.Select(x => x.RowId)))
            findings.Add("SOURCE_ROSTER_MISMATCH");
        if (orderedInput.Select(x => x.RowId).Distinct(StringComparer.Ordinal).Count() != orderedInput.Length)
            findings.Add("AMBIGUOUS_SOURCE_ROW");
        if (findings.Count > 0)
            return Block();

        var wantedOutput = new Dictionary<string, AcceptedRow>(StringComparer.Ordinal);
        var wantedQuarantine = new Dictionary<string, QuarantineReceipt>(StringComparer.Ordinal);
        var duplicateCount = 0;
        foreach (var group in orderedInput.GroupBy(x => x.LogicalKey, StringComparer.Ordinal))
        {
            var rows = group.ToArray();
            if (rows.Select(x => x.PayloadSha256).Distinct(StringComparer.Ordinal).Count() != 1)
            {
                // Never choose a majority or a first payload. Conflicting keys
                // have no accepted row and every input needs a matching receipt.
                foreach (var row in rows)
                    wantedQuarantine.Add(row.RowId,
                        new(request.BatchId, row.RowId, row.LogicalKey, row.PayloadSha256));
                continue;
            }
            // Only the declared equal digest supports the documentary deduction;
            // content bytes or semantic equality are not known.
            wantedOutput.Add(group.Key, new(request.BatchId, group.Key, rows[0].PayloadSha256,
                Array.AsReadOnly(rows.Select(x => x.RowId).Order(StringComparer.Ordinal).ToArray())));
            duplicateCount += rows.Length - 1;
        }

        if (orderedOutput.Select(x => x.LogicalKey).Distinct(StringComparer.Ordinal).Count() != orderedOutput.Length ||
            !wantedOutput.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(orderedOutput.Select(x => x.LogicalKey)))
            findings.Add("ACCEPTED_SCOPE_MISMATCH");
        foreach (var row in orderedOutput)
            if (!wantedOutput.TryGetValue(row.LogicalKey, out var wanted) ||
                row.PayloadSha256 != wanted.PayloadSha256 ||
                !row.SourceRowIds.SequenceEqual(wanted.SourceRowIds, StringComparer.Ordinal))
                findings.Add("ACCEPTED_LINEAGE_MISMATCH");

        if (orderedQuarantine.Select(x => x.SourceRowId).Distinct(StringComparer.Ordinal).Count() != orderedQuarantine.Length ||
            !wantedQuarantine.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(orderedQuarantine.Select(x => x.SourceRowId)))
            findings.Add("QUARANTINE_SCOPE_MISMATCH");
        foreach (var receipt in orderedQuarantine)
            if (!wantedQuarantine.TryGetValue(receipt.SourceRowId, out var wanted) || receipt != wanted)
                findings.Add("QUARANTINE_RECEIPT_MISMATCH");

        var acceptedMembership = orderedOutput.SelectMany(x => x.SourceRowIds).ToArray();
        if (acceptedMembership.Distinct(StringComparer.Ordinal).Count() != acceptedMembership.Length ||
            acceptedMembership.Intersect(orderedQuarantine.Select(x => x.SourceRowId), StringComparer.Ordinal).Any())
            findings.Add("AMBIGUOUS_OR_OVERLAPPING_DISPOSITION");
        if (orderedInput.Length != wantedOutput.Count + duplicateCount + wantedQuarantine.Count)
            findings.Add("POPULATION_NOT_CONSERVED");
        if (findings.Count > 0)
            return Block();
        return new("SYNTHETIC_BATCH_RECONCILIATION_ONLY", expected.Length, orderedInput.Length,
            wantedOutput.Count, duplicateCount, wantedQuarantine.Count, Array.Empty<string>(), digest);
    }

    private static bool Id(string? value, string prefix) => value is { Length: <= 80 } &&
        value.Length > prefix.Length && value.StartsWith(prefix, StringComparison.Ordinal) &&
        value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    private static bool Digest(string? value) => value is { Length: 64 } && value.Any(c => c != '0') &&
        value.All(c => c is >= 'A' and <= 'F' or >= '0' and <= '9');

    private static T[] Snapshot<T>(IReadOnlyList<T> source, int minimum, int maximum)
    {
        var count = source.Count;
        if (count < minimum || count > maximum)
            throw new ArgumentException("Invalid synthetic population dimensions.");
        var result = new T[count];
        try
        {
            for (var i = 0; i < count; i++)
                result[i] = source[i];
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ArgumentException("Declared synthetic population changed.");
        }
        catch (IndexOutOfRangeException)
        {
            throw new ArgumentException("Declared synthetic population changed.");
        }
        if (source.Count != count)
            throw new ArgumentException("Declared synthetic population changed.");
        return result;
    }
}
