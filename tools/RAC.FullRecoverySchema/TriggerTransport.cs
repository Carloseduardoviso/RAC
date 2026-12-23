using System.Text;
using System.Text.RegularExpressions;

internal static class TriggerTransport
{
    private static readonly Regex DirectTrigger = new(@"(?im)^\s*CREATE\s+(?:OR\s+ALTER\s+)?TRIGGER\b");
    private static readonly Regex NamedTrigger = new(@"(?i)^CREATE\s+TRIGGER\s+rac\.(?<name>[A-Za-z0-9_]+)\b");

    internal static string Rewrite(string script, IReadOnlyDictionary<string,string> payloads)
    {
        if (payloads.Count == 0) throw new InvalidOperationException("No trigger operations.");
        var masked = MaskCommentsAndStrings(script);
        var direct = DirectTrigger.Matches(masked);
        if (direct.Count != payloads.Count)
            throw new InvalidOperationException("Unexpected direct trigger count.");
        foreach (var payload in payloads)
        {
            var match = NamedTrigger.Match(payload.Value.TrimStart());
            if (!match.Success || match.Groups["name"].Value != payload.Key)
                throw new InvalidOperationException("Unexpected trigger operation name.");
            // The raw SqlOperation text must occur exactly once in the generated script.
            // Do not guess where statements or trigger bodies end.
            var start = script.IndexOf(payload.Value, StringComparison.Ordinal);
            if (start < 0 || script.IndexOf(payload.Value, start + payload.Value.Length, StringComparison.Ordinal) >= 0)
                throw new InvalidOperationException("Trigger operation is missing or duplicated.");
            // Confirm the exact occurrence is a real direct definition, not a quoted string
            // or commented occurrence, by comparing the unmasked header at that position.
            var header = NamedTrigger.Match(masked[start..].TrimStart());
            if (!header.Success || header.Groups["name"].Value != payload.Key)
                throw new InvalidOperationException("Trigger operation was not a direct SQL command.");
        }
        foreach (var payload in payloads)
        {
            var escaped = payload.Value.Replace("'", "''", StringComparison.Ordinal);
            if (escaped.Replace("''", "'", StringComparison.Ordinal) != payload.Value)
                throw new InvalidOperationException("Payload roundtrip mismatch.");
            script = script.Replace(payload.Value, "EXEC(N'" + escaped + "');", StringComparison.Ordinal);
        }
        if (DirectTrigger.IsMatch(MaskCommentsAndStrings(script)))
            throw new InvalidOperationException("Direct trigger remained after normalization.");
        return script;
    }

    // Retain code and line boundaries; mask SQL strings and comments. This is
    // deliberately not a SQL parser; it only detects direct CREATE TRIGGER headers.
    private static string MaskCommentsAndStrings(string input)
    {
        var chars = input.ToCharArray();
        var state = 0; // 0 code, 1 string, 2 line comment, 3 block comment, 4 bracket identifier, 5 quoted identifier
        var blocks = 0;
        for (var i = 0; i < chars.Length; i++)
        {
            var ch = input[i];
            var next = i + 1 < chars.Length ? input[i + 1] : '\0';
            void Blank(int index) { if (input[index] is not '\r' and not '\n') chars[index] = ' '; }
            if (state == 0)
            {
                if (ch == '\'') { state = 1; Blank(i); }
                else if (ch == '-' && next == '-') { state = 2; Blank(i); Blank(++i); }
                else if (ch == '/' && next == '*') { state = 3; blocks = 1; Blank(i); Blank(++i); }
                else if (ch == '[') state = 4;
                else if (ch == '"') state = 5;
            }
            else if (state == 1)
            {
                Blank(i);
                if (ch == '\'' && next == '\'') Blank(++i);
                else if (ch == '\'') state = 0;
            }
            else if (state == 2)
            {
                Blank(i);
                if (ch is '\r' or '\n') state = 0;
            }
            else if (state == 3)
            {
                Blank(i);
                if (ch == '/' && next == '*') { blocks++; Blank(++i); }
                else if (ch == '*' && next == '/') { Blank(++i); if (--blocks == 0) state = 0; }
            }
            else if (state == 4)
            {
                if (ch == ']' && next == ']') i++;
                else if (ch == ']') state = 0;
            }
            else if (state == 5)
            {
                if (ch == '"' && next == '"') i++;
                else if (ch == '"') state = 0;
            }
        }
        if (state is 1 or 3 or 4 or 5) throw new InvalidOperationException("Unterminated SQL literal or comment.");
        return new string(chars);
    }

    internal static void VerifyFixtures()
    {
        const string payload = "CREATE TRIGGER rac.TR_Test ON rac.Test AFTER UPDATE AS BEGIN THROW 51000, 'can''t update', 1; END;";
        var map = new Dictionary<string,string> { ["TR_Test"] = payload };
        var start = "BEGIN TRANSACTION;\n-- CREATE TRIGGER rac.TR_Comment\n/*\nCREATE TRIGGER rac.TR_Comment2\n*/\n";
        var end = "\nINSERT INTO [__EFMigrationsHistory] VALUES ('fixture','v');\nCOMMIT;\nGO";
        var wrapped = Rewrite(start + payload + end, map);
        var expected = start + "EXEC(N'" + payload.Replace("'", "''") + "');" + end;
        if (wrapped != expected) throw new InvalidOperationException("SQL payload or transaction changed.");
        Console.WriteLine("PASS payload quote roundtrip/comments/transaction");
        void Reject(string script, IReadOnlyDictionary<string,string> expectedPayload, string name)
        {
            try { Rewrite(script, expectedPayload); }
            catch (InvalidOperationException) { Console.WriteLine("PASS " + name); return; }
            throw new InvalidOperationException("Expected rejection: " + name);
        }
        Reject(wrapped, map, "already normalized rejected, no duplication");
        Reject(payload + "\n" + payload, map, "duplicate direct payload rejected");
        Reject(payload + "\nCREATE TRIGGER rac.TR_Unknown ON rac.Test AFTER UPDATE AS RETURN;", map, "unknown trigger rejected");
        Reject("-- " + payload, map, "comment-only payload rejected");
        Reject(payload, new Dictionary<string,string> { ["TR_Other"] = payload }, "name mismatch rejected");
        Reject(payload.Replace("can't", "other") + "/*", map, "unterminated SQL rejected");
    }
}
