using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using RAC.Infrastructure;

if (args is ["--verify-session-options"])
    return BatchDiagnostic.VerifySessionOffline();
if (args is ["--diagnose-session-qi-off", "--confirm-localdb-guid"])
    return await BatchDiagnostic.RunWriteFixture(BatchDiagnostic.SessionMode.QuotedIdentifierOff);
if (args is ["--diagnose-session-preamble", "--confirm-localdb-guid"])
    return await BatchDiagnostic.RunWriteFixture(BatchDiagnostic.SessionMode.PreambleOverride);
if (args is ["--diagnose-session-required", "--confirm-localdb-guid"])
    return await BatchDiagnostic.RunWriteFixture(BatchDiagnostic.SessionMode.Required);
if (args is ["--verify-batch-diagnostic"])
    return BatchDiagnostic.VerifyOffline();
if (args is ["--probe-localdb-master"])
    return await BatchDiagnostic.ProbeMaster();
if (args is ["--diagnose-pinned-batches", "--confirm-localdb-guid"])
    return await BatchDiagnostic.RunWriteFixture();
if (args is ["--verify-index-transport"])
    return IndexTransport.Verify();
if (args is ["--verify-transport"])
{
    TriggerTransport.VerifyFixtures();
    return 0;
}
if (args is not ["--generate-pinned-schema"])
    return 2;

// No host, configuration, secret or operational database is read. This endpoint is
// intentionally unusable. IMigrator.GenerateScript produces SQL without connecting.
using var db = new RacDbContext(new DbContextOptionsBuilder<RacDbContext>()
    .UseSqlServer("Server=127.0.0.1,1;Database=RAC_DRILL_DO_NOT_CONNECT;User ID=offline;Password=offline;Connect Timeout=1;Encrypt=True;TrustServerCertificate=True").Options);
var ids = db.Database.GetMigrations().ToArray();
var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", ids))));
if (ids.Length != 38 || ids[^1] != "20261203170315_HumanScientificDecisionAudit" ||
    digest != "C95E2AD89DEDE90F85F71C847B18C311A4A903EF901C7BECD7AE2FFF421C0358")
{
    Console.Error.WriteLine("Pinned migration inventory mismatch; no schema generated.");
    return 1;
}
// This runner creates a new empty GUID database. Idempotent IF wrappers are
// invalid for three historical direct CREATE TRIGGER commands.
var script = db.GetService<IMigrator>().GenerateScript();
var expected = new Dictionary<string,string>(StringComparer.Ordinal)
{
    ["TR_ScientificAssessments_AppendOnly"] = "20261203145405_ScientificAssessmentAudit",
    ["TR_IndependentReviewerDeclarations_AppendOnly"] = "20261203165000_IndependentReviewerDeclarationAudit",
    ["TR_HumanScientificDecisions_AppendOnly"] = "20261203170315_HumanScientificDecisionAudit"
};
var operations = new Dictionary<string,string>(StringComparer.Ordinal);
var assembly = db.GetService<IMigrationsAssembly>();
foreach (var pair in assembly.Migrations)
{
    var migration = assembly.CreateMigration(pair.Value, db.Database.ProviderName!);
    foreach (var op in migration.UpOperations.OfType<SqlOperation>())
    {
        var direct = Regex.Match(op.Sql.TrimStart(), @"(?i)^CREATE\s+(?:OR\s+ALTER\s+)?TRIGGER\b");
        if (!direct.Success) continue;
        var name = Regex.Match(op.Sql.TrimStart(), @"(?i)^CREATE\s+TRIGGER\s+rac\.(?<name>[A-Za-z0-9_]+)\b");
        var key = name.Groups["name"].Value;
        if (!name.Success || !expected.TryGetValue(key, out var migrationId) || migrationId != pair.Key ||
            op.SuppressTransaction || !operations.TryAdd(key, op.Sql))
            throw new InvalidOperationException("Unexpected direct historical trigger operation.");
    }
}
if (operations.Count != expected.Count) throw new InvalidOperationException("Expected three direct trigger operations.");
var begins = Regex.Matches(script, @"(?im)^\s*BEGIN TRANSACTION;").Count;
var commits = Regex.Matches(script, @"(?im)^\s*COMMIT;").Count;
script = TriggerTransport.Rewrite(script, operations);
const string indexMigration = "20261116133553_DurableSimulatorState";
var indexMetadata = assembly.Migrations[indexMigration];
var pinnedIndexMigration = assembly.CreateMigration(indexMetadata, db.Database.ProviderName!);
var indexOperations = pinnedIndexMigration.UpOperations.OfType<CreateIndexOperation>()
    .Where(x => x.Name == "IX_Positions_SimulationKey" && x.Schema == "rac" && x.Table == "Positions").ToArray();
if (indexOperations.Length != 1 || !indexOperations[0].IsUnique ||
    !indexOperations[0].Columns.SequenceEqual(new[] { "SimulationKey" }) ||
    indexOperations[0].Filter != "[SimulationKey] IS NOT NULL")
    throw new InvalidOperationException("Pinned SimulationKey index metadata mismatch.");
var indexModel = db.GetService<IModelRuntimeInitializer>().Initialize(pinnedIndexMigration.TargetModel, designTime: true);
var indexCommands = db.GetService<IMigrationsSqlGenerator>()
    .Generate(new MigrationOperation[] { indexOperations[0] }, indexModel, MigrationsSqlGenerationOptions.Default);
if (indexCommands.Count != 1 || indexCommands[0].TransactionSuppressed)
    throw new InvalidOperationException("Unexpected generated index command.");
script = IndexTransport.Rewrite(script, indexCommands[0].CommandText,
    "CREATE UNIQUE INDEX [IX_Positions_SimulationKey] ON [rac].[Positions]");
Console.WriteLine("NORMALIZED_INDEX=20261116133553_DurableSimulatorState/IX_Positions_SimulationKey");
if (Regex.Matches(script, @"(?im)^\s*BEGIN TRANSACTION;").Count != begins ||
    Regex.Matches(script, @"(?im)^\s*COMMIT;").Count != commits ||
    Regex.Matches(script, @"(?im)^\s*INSERT INTO \[__EFMigrationsHistory\]").Count != 38 ||
    Regex.Matches(script, @"(?i)\bCREATE\s+TRIGGER\b").Count != 7)
    throw new InvalidOperationException("Transaction/history/trigger inventory changed.");
Console.WriteLine($"NORMALIZED_TRIGGERS={operations.Count} TOTAL_TRIGGERS=7 HISTORY_INSERTS=38 TRANSACTIONS={begins}/{commits}");
foreach (var batch in Regex.Split(script, @"(?im)^\s*GO\s*(?:--[^\r\n]*)?\r?$"))
{
    const string trigger = @"(?im)^\s*CREATE\s+(?:OR\s+ALTER\s+)?TRIGGER\b";
    if (Regex.IsMatch(batch, trigger) &&
        !Regex.IsMatch(batch.TrimStart(), @"(?i)^CREATE\s+(?:OR\s+ALTER\s+)?TRIGGER\b"))
    {
        Console.Error.WriteLine("Direct CREATE TRIGGER is not first in SQL batch; schema rejected.");
        return 1;
    }
}
script = BatchDiagnostic.BuildRequiredPreamble() + script;
var bytes = Encoding.UTF8.GetBytes(script);
using (var output = new FileStream("rac-drill-schema.sql", FileMode.CreateNew, FileAccess.Write, FileShare.None))
    output.Write(bytes);
Console.WriteLine($"MIGRATIONS={ids.Length} LAST={ids[^1]} IDS_SHA256={digest}");
Console.WriteLine($"SCHEMA_BYTES={bytes.Length} SCHEMA_SHA256={Convert.ToHexString(SHA256.HashData(bytes))}");
return 0;
