using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

internal static class BatchDiagnostic
{
    private const string SchemaSha = "4F44A2C3D4603A079655D3D8494937B630FAF522C06E24624E7B0F2515BF07B1";
    private const string IdsSha = "C95E2AD89DEDE90F85F71C847B18C311A4A903EF901C7BECD7AE2FFF421C0358";
    private const string Instance = @"(localdb)\MSSQLLocalDB";
    private sealed record Batch(int Ordinal, int StartLine, string Id, string Text);

    private static SqlConnectionStringBuilder ConnectionBuilder() => new()
    {
        DataSource = Instance, InitialCatalog = "master", IntegratedSecurity = true,
        Pooling = false, ConnectTimeout = 10, Encrypt = SqlConnectionEncryptOption.Mandatory,
        TrustServerCertificate = true, ApplicationName = "RAC-Synthetic-Batch-Diagnostic-DotNet"
    };

    // GO is a client delimiter only when outside SQL literals/comments/identifiers.
    // Preserve every character of a batch, including literal line endings.
    private static IReadOnlyList<Batch> Split(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql)) throw new InvalidOperationException("Empty SQL.");
        var result = new List<Batch>();
        var state = 0; // code, string, line comment, block comment, bracket, quoted identifier
        var depth = 0;
        var lineNumber = 0;
        var start = 1;
        var builder = new StringBuilder();
        foreach (var line in Regex.Split(sql, @"(?<=\n)"))
        {
            lineNumber++;
            if (state == 0)
            {
                if (Regex.IsMatch(line, @"^\s*GO\s*(?:--[^\r\n]*)?\r?\n?$", RegexOptions.IgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(builder.ToString())) throw new InvalidOperationException("Empty GO batch.");
                    result.Add(new(result.Count + 1, start, "", builder.ToString()));
                    builder.Clear();
                    start = lineNumber + 1;
                    continue;
                }
                if (Regex.IsMatch(line, @"^\s*GO\b", RegexOptions.IgnoreCase) ||
                    Regex.IsMatch(line, @"^\s*(:|!!)"))
                    throw new InvalidOperationException("Unsupported client command.");
            }
            builder.Append(line);
            for (var i = 0; i < line.Length; i++)
            {
                var ch = line[i];
                var next = i + 1 < line.Length ? line[i + 1] : '\0';
                switch (state)
                {
                    case 0:
                        if (ch == '\'') state = 1;
                        else if (ch == '-' && next == '-') { state = 2; i++; }
                        else if (ch == '/' && next == '*') { state = 3; depth = 1; i++; }
                        else if (ch == '[') state = 4;
                        else if (ch == '"') state = 5;
                        break;
                    case 1:
                        if (ch == '\'' && next == '\'') i++;
                        else if (ch == '\'') state = 0;
                        break;
                    case 2: if (ch == '\n') state = 0; break;
                    case 3:
                        if (ch == '/' && next == '*') { depth++; i++; }
                        else if (ch == '*' && next == '/') { i++; if (--depth == 0) state = 0; }
                        break;
                    case 4:
                        if (ch == ']' && next == ']') i++;
                        else if (ch == ']') state = 0;
                        break;
                    case 5:
                        if (ch == '"' && next == '"') i++;
                        else if (ch == '"') state = 0;
                        break;
                }
            }
            if (state == 2) state = 0;
        }
        if (state != 0 || !string.IsNullOrWhiteSpace(builder.ToString()))
            throw new InvalidOperationException("Unterminated SQL state or final GO batch.");
        return result;
    }

    private static IReadOnlyList<Batch> Inventory(string sql)
    {
        var batches = Split(sql);
        if (batches.Count != 39) throw new InvalidOperationException("Expected 39 pinned batches.");
        var ids = new List<string>();
        var rows = new List<Batch>();
        var pattern = @"(?is)INSERT\s+INTO\s+\[__EFMigrationsHistory\]\s*\(\[MigrationId\],\s*\[ProductVersion\]\)\s*VALUES\s*\(N'(?<id>\d{14}_[A-Za-z0-9_]+)',\s*N'10\.0\.5'\)";
        foreach (var batch in batches)
        {
            var markers = Regex.Matches(batch.Text, pattern);
            if (batch.Ordinal == 1)
            {
                if (markers.Count != 0 || !Regex.IsMatch(batch.Text, @"(?i)CREATE TABLE \[__EFMigrationsHistory\]"))
                    throw new InvalidOperationException("History setup mismatch.");
                rows.Add(batch with { Id = "HISTORY_SETUP" });
            }
            else
            {
                if (markers.Count != 1 || !Regex.IsMatch(batch.Text, @"(?im)^\s*BEGIN TRANSACTION;") ||
                    !Regex.IsMatch(batch.Text, @"(?im)^\s*COMMIT;"))
                    throw new InvalidOperationException("Migration batch marker mismatch.");
                var id = markers[0].Groups["id"].Value;
                ids.Add(id);
                rows.Add(batch with { Id = id });
            }
        }
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", ids))));
        if (ids.Count != 38 || hash != IdsSha) throw new InvalidOperationException("Pinned migration inventory mismatch.");
        return rows;
    }

    private static string ReadPinnedSchema()
    {
        // The CLI accepts no caller-supplied file or connection. Run it from the
        // pinned checkout as documented. The file hash binds the exact reviewed bytes.
        var directory = new DirectoryInfo(Environment.CurrentDirectory);
        if (directory.Name != "Stage02-FullRecoverySchema-30d8e9a" ||
            (directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Expected pinned schema checkout.");
        var file = new FileInfo(Path.Combine(directory.FullName, "rac-drill-schema.sql"));
        if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length != 46633)
            throw new InvalidOperationException("Pinned schema artifact missing.");
        var bytes = File.ReadAllBytes(file.FullName);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != SchemaSha)
            throw new InvalidOperationException("Pinned schema digest mismatch.");
        return Encoding.UTF8.GetString(bytes);
    }

    internal static int VerifyOffline()
    {
        using var connection = new SqlConnection(ConnectionBuilder().ConnectionString);
        if (connection.State != ConnectionState.Closed || connection.DataSource != Instance ||
            connection.Database != "master" || !ConnectionBuilder().IntegratedSecurity ||
            ConnectionBuilder().Pooling)
            throw new InvalidOperationException("Connection builder boundary mismatch.");
        Console.WriteLine("PASS Microsoft.Data.SqlClient fixed LocalDB connection, closed");
        var fixture = "SELECT N'first\nGO\nlast';\nGO\n/*\nGO\n*/ SELECT 1;\nGO\n";
        var rows = Split(fixture);
        if (rows.Count != 2 || !rows[0].Text.Contains("GO\nlast") || !rows[1].Text.Contains("GO\n*/") ||
            rows[1].StartLine != 5 || rows[1].Ordinal != 2)
            throw new InvalidOperationException("GO lexical preservation failed.");
        Console.WriteLine("PASS GO in literals/comments and exact ordinal");
        void Reject(Action action, string label)
        {
            try { action(); }
            catch (InvalidOperationException) { Console.WriteLine("PASS " + label); return; }
            throw new InvalidOperationException("Expected rejection: " + label);
        }
        Reject(() => Split("SELECT 1;\nGO 2"), "GO repeat rejected");
        Reject(() => Split("SELECT 1;\n:CONNECT foreign"), "SQLCMD directive rejected");
        Reject(() => Split("SELECT 'unterminated"), "unterminated SQL literal rejected");
        Reject(() => Split("SELECT 1; /* unterminated"), "unterminated SQL comment rejected");
        var pinned = ReadPinnedSchema();
        var inventory = Inventory(pinned);
        if (inventory.Count != 39 || inventory[0].Id != "HISTORY_SETUP" ||
            inventory[^1].Id != "20261203170315_HumanScientificDecisionAudit")
            throw new InvalidOperationException("Pinned inventory mismatch.");
        Console.WriteLine("PASS 39 batches / 38 pinned migration IDs");
        Reject(() => Inventory(pinned.Replace("20261203170315_HumanScientificDecisionAudit",
            "20261203170315_Foreign", StringComparison.Ordinal)), "invalid inventory rejected");
        return 0;
    }


    private static async Task<object?> Scalar(SqlConnection connection, string sql)
    {
        await using var cmd = new SqlCommand(sql, connection) { CommandTimeout = 60 };
        return await cmd.ExecuteScalarAsync();
    }

    private static async Task Execute(SqlConnection connection, string sql)
    {
        await using var cmd = new SqlCommand(sql, connection) { CommandTimeout = 90 };
        await cmd.ExecuteNonQueryAsync();
    }

    internal static async Task<int> ProbeMaster()
    {
        try
        {
            await using var connection = new SqlConnection(ConnectionBuilder().ConnectionString);
            await connection.OpenAsync();
            if (Convert.ToInt32(await Scalar(connection, "SELECT CAST(SERVERPROPERTY('IsLocalDB') AS int);")) != 1 ||
                Convert.ToInt32(await Scalar(connection, "SELECT 1;")) != 1)
                throw new InvalidOperationException("LocalDB probe guard failed.");
            Console.WriteLine("MASTER_PROBE_OK SELECT_1=1 IS_LOCALDB=1");
            return 0;
        }
        catch (SqlException ex)
        {
            foreach (SqlError error in ex.Errors)
                Console.WriteLine($"MASTER_PROBE_SQL_ERROR Number={error.Number} Class={error.Class} State={error.State} Line={error.LineNumber}");
            return 3;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"MASTER_PROBE_FAILED Type={ex.GetType().Name}");
            return 1;
        }
    }

    internal enum SessionMode { Default, QuotedIdentifierOff, Required, PreambleOverride }

    // SQL Server requires these seven session settings for filtered/computed
    // indexes. The negative fixture changes only QUOTED_IDENTIFIER.
    private static string SessionSetup(SessionMode mode)
    {
        var quoted = mode switch
        {
            SessionMode.QuotedIdentifierOff or SessionMode.PreambleOverride => "OFF",
            SessionMode.Required => "ON",
            _ => throw new InvalidOperationException("Explicit session mode required.")
        };
        return "SET ANSI_NULLS ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; " +
            "SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET QUOTED_IDENTIFIER " + quoted +
            "; SET NUMERIC_ROUNDABORT OFF;";
    }
    private const string SessionProperties = "SELECT CONCAT(" +
        "CONVERT(int,SESSIONPROPERTY('ANSI_NULLS')),','," +
        "CONVERT(int,SESSIONPROPERTY('ANSI_PADDING')),','," +
        "CONVERT(int,SESSIONPROPERTY('ANSI_WARNINGS')),','," +
        "CONVERT(int,SESSIONPROPERTY('ARITHABORT')),','," +
        "CONVERT(int,SESSIONPROPERTY('CONCAT_NULL_YIELDS_NULL')),','," +
        "CONVERT(int,SESSIONPROPERTY('QUOTED_IDENTIFIER')),','," +
        "CONVERT(int,SESSIONPROPERTY('NUMERIC_ROUNDABORT')));";
    private static string ExpectedSession(SessionMode mode) => mode switch
    {
        SessionMode.QuotedIdentifierOff or SessionMode.PreambleOverride => "1,1,1,1,1,0,0",
        SessionMode.Required => "1,1,1,1,1,1,0",
        _ => throw new InvalidOperationException("Explicit session mode required.")
    };
    private static void AssertSession(SessionMode mode, string? actual)
    {
        if (actual != ExpectedSession(mode))
            throw new InvalidOperationException("SQL session property mismatch.");
    }
    internal static string BuildRequiredPreamble() =>
        SessionSetup(SessionMode.Required) + Environment.NewLine +
        "IF (" + SessionProperties.TrimEnd(';') + ") <> N'" + ExpectedSession(SessionMode.Required) +
        "' THROW 51006, 'Synthetic recovery SQL session options mismatch.', 1;" + Environment.NewLine;

    internal static int VerifySessionOffline()
    {
        var negative = SessionSetup(SessionMode.QuotedIdentifierOff);
        var positive = SessionSetup(SessionMode.Required);
        if (negative.Replace("QUOTED_IDENTIFIER OFF", "QUOTED_IDENTIFIER ON", StringComparison.Ordinal) != positive ||
            !positive.Contains("NUMERIC_ROUNDABORT OFF", StringComparison.Ordinal))
            throw new InvalidOperationException("Session fixture differs outside QI.");
        Console.WriteLine("PASS exact seven required session settings; QI only negative difference");
        AssertSession(SessionMode.QuotedIdentifierOff, "1,1,1,1,1,0,0");
        AssertSession(SessionMode.Required, "1,1,1,1,1,1,0");
        Console.WriteLine("PASS expected session property tuples");
        AssertSession(SessionMode.PreambleOverride, "1,1,1,1,1,0,0");
        var preamble = BuildRequiredPreamble();
        if (!preamble.StartsWith(positive + Environment.NewLine, StringComparison.Ordinal) ||
            !preamble.Contains("SESSIONPROPERTY('QUOTED_IDENTIFIER')", StringComparison.Ordinal) ||
            !preamble.Contains("THROW 51006", StringComparison.Ordinal) ||
            Regex.IsMatch(preamble, @"(?im)^\s*GO\s*$"))
            throw new InvalidOperationException("Required preamble boundary mismatch.");
        Console.WriteLine("PASS preamble verifies exact required tuple without new GO batch");
        void Reject(Action action, string label)
        {
            try { action(); }
            catch (InvalidOperationException) { Console.WriteLine("PASS " + label); return; }
            throw new InvalidOperationException("Expected rejection: " + label);
        }
        Reject(() => AssertSession(SessionMode.Required, "1,1,1,1,1,0,0"), "required rejects QI OFF");
        Reject(() => AssertSession(SessionMode.QuotedIdentifierOff, "1,1,1,1,1,1,0"), "negative rejects QI ON");
        Reject(() => AssertSession(SessionMode.Required, "1,1,1,1,1,1,1"), "required rejects NUMERIC_ROUNDABORT ON");
        Reject(() => SessionSetup(SessionMode.Default), "default has no explicit mutation");
        Reject(() => AssertSession(SessionMode.Required, null), "missing session properties rejected");
        return 0;
    }

    internal static async Task<int> RunWriteFixture(SessionMode sessionMode = SessionMode.Default)
    {
        // Requires explicit approval outside the CLI. No user-supplied DB/instance.
        if (!OperatingSystem.IsWindows()) return 2;
        var batches = Inventory(ReadPinnedSchema());
        var run = Guid.NewGuid().ToString("N");
        var db = "RAC_DRILL_DIAG_" + run;
        if (!Regex.IsMatch(db, @"\ARAC_DRILL_DIAG_[a-f0-9]{32}\z")) return 2;
        await using var connection = new SqlConnection(ConnectionBuilder().ConnectionString);
        var phase = "CONNECT";
        var created = false;
        var marked = false;
        var identity = 0;
        var completed = 0;
        var success = false;
        var cleanup = false;
        async Task AssertLocal()
        {
            if (Convert.ToInt32(await Scalar(connection, "SELECT CAST(SERVERPROPERTY('IsLocalDB') AS int);")) != 1)
                throw new InvalidOperationException("LocalDB identity guard.");
        }
        async Task AssertOwned()
        {
            if (!string.Equals(await Scalar(connection, "SELECT DB_NAME();") as string, db, StringComparison.Ordinal) ||
                Convert.ToInt32(await Scalar(connection, "SELECT DB_ID();")) != identity ||
                !string.Equals(await Scalar(connection, "SELECT CONVERT(nvarchar(64),value) FROM sys.extended_properties WHERE class=0 AND name=N'RacDrillOwner';") as string, run, StringComparison.Ordinal))
                throw new InvalidOperationException("GUID DB identity/marker mismatch.");
        }
        try
        {
            await connection.OpenAsync();
            await AssertLocal();
            phase = "CREATE_GUID_DB";
            if (await Scalar(connection, $"SELECT DB_ID(N'{db}');") is not DBNull)
                throw new InvalidOperationException("GUID DB collision.");
            await Execute(connection, $"CREATE DATABASE [{db}];");
            created = true;
            identity = Convert.ToInt32(await Scalar(connection, $"SELECT DB_ID(N'{db}');"));
            if (identity <= 4) throw new InvalidOperationException("Unexpected DB identity.");
            connection.ChangeDatabase(db);
            if (connection.Database != db ||
                Convert.ToInt32(await Scalar(connection, "SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0;")) != 0)
                throw new InvalidOperationException("Expected new empty GUID DB.");
            await Execute(connection, $"EXEC sys.sp_addextendedproperty @name=N'RacDrillOwner',@value=N'{run}';");
            marked = true;
            if (sessionMode != SessionMode.Default)
            {
                phase = "SESSION_OPTIONS";
                await AssertOwned();
                await Execute(connection, SessionSetup(sessionMode));
                var properties = await Scalar(connection, SessionProperties) as string;
                AssertSession(sessionMode, properties);
                Console.WriteLine($"SESSION_MODE={sessionMode} FLAGS={properties}");
            }
            foreach (var batch in batches)
            {
                phase = $"APPLY_BATCH_{batch.Ordinal}";
                await AssertOwned();
                try { await Execute(connection, batch.Text); }
                catch (SqlException ex)
                {
                    var error = ex.Errors.Cast<SqlError>().FirstOrDefault(x => x.Class >= 11) ?? ex.Errors[0];
                    Console.WriteLine($"BATCH_SQL_ERROR ordinal={batch.Ordinal} migration={batch.Id} number={error.Number} line={error.LineNumber} globalLine={batch.StartLine + error.LineNumber - 1}");
                    return 3;
                }
                completed++;
                if (sessionMode == SessionMode.PreambleOverride && batch.Ordinal == 1)
                {
                    var afterPreamble = await Scalar(connection, SessionProperties) as string;
                    AssertSession(SessionMode.Required, afterPreamble);
                    Console.WriteLine($"SESSION_PREAMBLE_FLAGS={afterPreamble}");
                }
                Console.WriteLine($"BATCH_OK ordinal={batch.Ordinal} migration={batch.Id}");
            }
            phase = "VERIFY_HISTORY";
            await AssertOwned();
            if (Convert.ToInt32(await Scalar(connection, "SELECT COUNT(*) FROM dbo.__EFMigrationsHistory;")) != 38)
                throw new InvalidOperationException("Migration history mismatch.");
            success = true;
        }
        catch (SqlException ex)
        {
            foreach (SqlError error in ex.Errors)
                Console.WriteLine($"DIAGNOSTIC_SQL_ERROR stage={phase} number={error.Number} line={error.LineNumber}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"DIAGNOSTIC_FAILED stage={phase} type={ex.GetType().Name}");
        }
        finally
        {
            if (created)
            {
                try
                {
                    if (!marked) throw new InvalidOperationException("Ownership marker absent.");
                    if (connection.State != ConnectionState.Open)
                    {
                        await connection.OpenAsync();
                        await AssertLocal();
                        connection.ChangeDatabase(db);
                    }
                    await Execute(connection, "IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;");
                    await AssertOwned();
                    connection.ChangeDatabase("master");
                    await AssertLocal();
                    if (Convert.ToInt32(await Scalar(connection, $"SELECT DB_ID(N'{db}');")) != identity)
                        throw new InvalidOperationException("Cleanup DB identity mismatch.");
                    await Execute(connection, $"DROP DATABASE [{db}];");
                    cleanup = await Scalar(connection, $"SELECT DB_ID(N'{db}');") is DBNull;
                }
                catch { Console.WriteLine($"CLEANUP_BLOCKED run={run}"); }
            }
            else cleanup = true;
            Console.WriteLine($"DIAGNOSTIC_END run={run} completed={completed} cleanup={cleanup} localdbOnly=true");
        }
        return success && cleanup ? 0 : 3;
    }
}
