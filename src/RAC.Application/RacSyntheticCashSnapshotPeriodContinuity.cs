using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacPatrimonialCashFlowAudit;
using Snapshot = RAC.Application.RacSyntheticPortfolioCashSnapshot;
using Continuity = RAC.Application.RacPatrimonialPeriodContinuity;

namespace RAC.Application;

/// <summary>
/// Binds separately declared fictional receipts to exact restored monthly snapshot
/// statements and source lines before reusing the existing continuity audit.
/// Consistency is not independent provenance, custody or financial authority.
/// </summary>
public static class RacSyntheticCashSnapshotPeriodContinuity
{
    public sealed record Input(Snapshot Snapshot, Continuity.MonthInput DeclaredMonth);
    public sealed record MonthIdentity(DateOnly Start, DateOnly End, string SnapshotSha256);
    public sealed record BoundReport(Continuity.Report Continuity, IReadOnlyList<MonthIdentity> Months, string? BindingSha256)
    {
        public bool IndependentEvidenceAuthenticated => false;
    }

    public static BoundReport Evaluate(Continuity.Request request, IReadOnlyList<Input> input)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(input);
        if (request.Mode != RacPatrimonialSimulation.SyntheticMode || request.OwnerId != "synth_owner" ||
            request.Months is < 2 or > 12 || input.Count != request.Months ||
            request.ExpectedAccounts is null || request.ExpectedAccounts.Count is < 1 or > 64)
            throw new ArgumentException("Invalid fictional snapshot continuity scope.");
        var items = input.Take(13).ToArray();
        if (items.Length != request.Months || items.Any(x => x is null || x.Snapshot is null || x.DeclaredMonth is null))
            throw new ArgumentException("Expected one fictional snapshot per month.");
        var start = request.StartUtc.ToUniversalTime();
        if (start == default || start.Day != 1 || start.TimeOfDay != TimeSpan.Zero || start.Year >= 9999)
            throw new ArgumentException("Invalid fictional monthly boundary.");
        var ordered = items.OrderBy(x => x.DeclaredMonth.StartUtc).ToArray();
        var expected = request.ExpectedAccounts.ToHashSet();
        if (expected.Count != request.ExpectedAccounts.Count)
            throw new ArgumentException("Duplicate fictional account scope.");

        var scope = ordered[0].Snapshot.Report.Accounts.Select(a => a.Scope).ToHashSet();
        var native = scope.Select(a => new Account(request.OwnerId, a.InstitutionId.ToLowerInvariant(),
            a.AccountId.ToLowerInvariant(), a.Currency)).ToHashSet();
        if (!native.SetEquals(expected))
            throw new ArgumentException("Fictional snapshot account scope differs.");

        var months = new List<Continuity.MonthInput>();
        var identities = new List<MonthIdentity>();
        int movementCount = 0;
        for (var i = 0; i < ordered.Length; i++)
        {
            var item = ordered[i];
            var monthStart = start.AddMonths(i);
            var monthEnd = monthStart.AddMonths(1);
            var report = item.Snapshot.Report;
            var declared = item.DeclaredMonth;
            if (declared.StartUtc != monthStart || report.Start != DateOnly.FromDateTime(monthStart.UtcDateTime) ||
                report.End != DateOnly.FromDateTime(monthEnd.UtcDateTime) || !report.Complete ||
                !scope.SetEquals(report.Accounts.Select(a => a.Scope)) ||
                declared.Statements is null || declared.Movements is null ||
                declared.Statements.Count != expected.Count || declared.Movements.Count > 10000 - movementCount)
                throw new ArgumentException("Fictional snapshot partition or coverage differs.");

            var statements = declared.Statements.Take(expected.Count + 1).ToArray();
            var movements = declared.Movements.Take(10001 - movementCount).ToArray();
            if (statements.Length != expected.Count || movements.Length != declared.Movements.Count ||
                movements.Length > 10000 - movementCount || statements.Any(s => s is null) ||
                movements.Any(m => m is null) ||
                statements.Select(s => s.Account).Distinct().Count() != statements.Length ||
                movements.Select(m => (m.Account, m.SourceLineId)).Distinct().Count() != movements.Length)
                throw new ArgumentException("Invalid or duplicate fictional receipts.");

            var parsed = item.Snapshot.RestoreStatementsForReview();
            if (parsed.Count != statements.Length || parsed.Sum(x => x.Movements.Count) != movements.Length)
                throw new ArgumentException("Fictional source-row coverage differs.");
            var byAccount = statements.ToDictionary(s => s.Account);
            var byLine = movements.ToDictionary(m => (m.Account, m.SourceLineId));
            foreach (var fixture in parsed)
            {
                var statement = fixture.Statement;
                // Caller-declared evidence IDs are distinct from parser placeholders.
                // All other fields, including exact source digest, must match the fixture.
                if (!byAccount.TryGetValue(statement.Account, out var supplied) ||
                    supplied.EvidenceId == statement.EvidenceId ||
                    (supplied with { EvidenceId = statement.EvidenceId }) != statement)
                    throw new ArgumentException("Fictional statement declaration differs.");
                foreach (var movement in fixture.Movements)
                    if (!byLine.TryGetValue((movement.Account, movement.SourceLineId), out var receipt) ||
                        receipt.EvidenceId == movement.EvidenceId ||
                        (receipt with { EvidenceId = movement.EvidenceId }) != movement)
                        throw new ArgumentException("Fictional movement declaration differs.");
            }

            movementCount += movements.Length;
            months.Add(new(monthStart, statements, movements));
            identities.Add(new(report.Start, report.End, item.Snapshot.SnapshotSha256));
        }

        var continuity = Continuity.Evaluate(request, months.AsReadOnly());
        if (!continuity.Reconciled)
            return new(continuity, Array.Empty<MonthIdentity>(), null);
        var binding = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_CASH_SNAPSHOT_CONTINUITY_BINDING_V1",
            Months = identities, ContinuitySha256 = continuity.EvidenceSha256
        })));
        return new(continuity, identities.AsReadOnly(), binding);
    }
}
