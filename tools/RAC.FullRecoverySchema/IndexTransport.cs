using System.Text.RegularExpressions;
internal static class IndexTransport
{
    // The operation is derived from the pinned EF migration; only this exact
    // generated command may move into its own SQL compilation unit.
    internal static string Rewrite(string script, string payload, string expectedHeader)
    {
        if (string.IsNullOrWhiteSpace(payload) ||
            !payload.StartsWith(expectedHeader, StringComparison.Ordinal) ||
            !payload.TrimEnd().EndsWith(';'))
            throw new InvalidOperationException("Unexpected index payload.");
        var headerMatches = Regex.Matches(script, @"(?m)^\s*" + Regex.Escape(expectedHeader));
        var start = script.IndexOf(payload, StringComparison.Ordinal);
        if (headerMatches.Count != 1 || start < 0 ||
            script.IndexOf(payload, start + payload.Length, StringComparison.Ordinal) >= 0)
            throw new InvalidOperationException("Expected unique direct index command.");
        var preceding = script[..start];
        var lastLine = preceding.LastIndexOf('\n');
        if (!string.IsNullOrWhiteSpace(preceding[(lastLine + 1)..]))
            throw new InvalidOperationException("Index command is not direct and standalone.");
        var escaped = payload.Replace("'", "''", StringComparison.Ordinal);
        if (escaped.Replace("''", "'", StringComparison.Ordinal) != payload)
            throw new InvalidOperationException("Index payload roundtrip failed.");
        return script[..start] + "EXEC(N'" + escaped + "');" + script[(start + payload.Length)..];
    }

    internal static int Verify()
    {
        const string header = "CREATE UNIQUE INDEX [IX_Positions_SimulationKey] ON [rac].[Positions]";
        const string payload = header + " ([SimulationKey]) WHERE [SimulationKey] IS NOT NULL;";
        var before = "BEGIN TRANSACTION;\nALTER TABLE [rac].[Positions] ADD [SimulationKey] nvarchar(100) NULL;\n";
        var after = "\nINSERT INTO [__EFMigrationsHistory] VALUES ('id','v');\nCOMMIT;\nGO";
        var expected = before + "EXEC(N'" + payload + "');" + after;
        if (Rewrite(before + payload + after, payload, header) != expected)
            throw new InvalidOperationException("Index command or transaction changed.");
        Console.WriteLine("PASS exact index payload/transaction unchanged");
        var quoted = header + " ([SimulationKey]) WHERE [SimulationKey] <> N'fixture';";
        if (!Rewrite(before + quoted + after, quoted, header).Contains("N''fixture''", StringComparison.Ordinal))
            throw new InvalidOperationException("Index literal escaping failed.");
        Console.WriteLine("PASS quote roundtrip");
        void Reject(string sql, string operation, string label)
        {
            try { Rewrite(sql, operation, header); }
            catch (InvalidOperationException) { Console.WriteLine("PASS " + label); return; }
            throw new InvalidOperationException("Expected rejection: " + label);
        }
        Reject(expected, payload, "already wrapped rejected");
        Reject(payload + "\n" + payload, payload, "duplicate direct command rejected");
        Reject("-- " + payload, payload, "comment-only command rejected");
        Reject(payload, payload.Replace("IX_Positions_SimulationKey", "IX_Foreign"), "foreign index rejected");
        return 0;
    }
}
