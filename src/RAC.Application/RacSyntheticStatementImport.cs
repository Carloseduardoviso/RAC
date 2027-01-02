using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using static RAC.Application.RacPatrimonialCashFlowAudit;

namespace RAC.Application;

/// <summary>Illustrative, read-only CSV fixture parser. No broker files, credentials, orders or external access.</summary>
public static class RacSyntheticStatementImport
{
    public static Report Evaluate(string fixture)
    {
        var parsed = Parse(fixture);
        var statement = parsed.Statement;
        return RacPatrimonialCashFlowAudit.Evaluate(
            new AuditRequest(statement.Account.OwnerId, statement.PeriodStartUtc, statement.PeriodEndUtc,
                statement.AvailableUtc, new[] { statement.Account }), new[] { statement }, parsed.Movements);
    }

    // These parser identities are local placeholders, never separate receipts.
    internal sealed record ParsedFixture(AccountStatement Statement, IReadOnlyList<Movement> Movements);

    internal static ParsedFixture Parse(string fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        if (fixture.Length > 262144) throw new ArgumentException("Fixture exceeds size limit.");
        var rows = fixture.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n');
        if (rows.Length is < 3 or > 1003 ||
            rows[0] != "source,account,currency,start,end,opening,closing,count" ||
            rows[2] != "line,booked,kind,amount")
            throw new ArgumentException("Expected declared synthetic fixture schema.");
        var header = rows[1].Split(',');
        if (header.Length != 8 || !Synthetic(header[0]) || !Synthetic(header[1]) ||
            header[2] is not ("BRL" or "USD" or "EUR"))
            throw new ArgumentException("Invalid fixture identity.");
        var start = Date(header[3]);
        var end = Date(header[4]);
        if (start >= end || end - start > TimeSpan.FromDays(366))
            throw new ArgumentException("Invalid fixture period.");
        var opening = Amount(header[5]);
        var closing = Amount(header[6]);
        var count = Amount(header[7]);
        if (count > 1000) throw new ArgumentException("Invalid declared row count.");
        var account = new Account("synth_owner", header[0].ToLowerInvariant(), header[1].ToLowerInvariant(), header[2]);
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fixture)));
        var statement = new AccountStatement(account, "synth_statement", digest,
            start, end, end, opening, closing, (int)count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var movements = new List<Movement>();
        foreach (var row in rows.Skip(3))
        {
            var fields = row.Split(',');
            if (fields.Length != 4 || !Synthetic(fields[0]) || !seen.Add(fields[0]))
                throw new ArgumentException("Invalid or duplicated fixture row.");
            var date = Date(fields[1]);
            if (date < start || date >= end) throw new ArgumentException("Row outside fixture period.");
            if (fields[2] is not ("Contribution" or "Withdrawal" or "Dividend" or "OtherIncome" or "Expense" or "Fee"))
                throw new ArgumentException("Unsupported fixture movement.");
            var amount = Amount(fields[3]);
            if (amount == 0) throw new ArgumentException("Invalid row amount.");
            movements.Add(new Movement(account, $"synth_mov_{movements.Count + 1}", fields[0].ToLowerInvariant(), digest,
                date, end, Enum.Parse<MovementKind>(fields[2]), amount, null));
        }
        return new(statement, movements.AsReadOnly());
    }

    private static bool Synthetic(string value) =>
        value.Length is > 6 and <= 64 && value.StartsWith("SYNTH_", StringComparison.Ordinal) &&
        value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
    private static DateTimeOffset Date(string value) =>
        DateTimeOffset.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            ? date : throw new ArgumentException("Invalid fixture date.");
    private static long Amount(string value) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) &&
        amount is >= 0 and <= 1_000_000_000_000
            ? amount : throw new ArgumentException("Invalid fixture amount.");
}