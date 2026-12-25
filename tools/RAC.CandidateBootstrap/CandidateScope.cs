using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using RAC.Api.Models;
using RAC.Api.Services;
using RAC.Domain;

namespace RAC.CandidateBootstrap;

// This tool has no arbitrary connection-string, database, username or server argument.
public sealed class CandidateScope
{
    public const string InventorySha = "8D804A457C6F76CF063231A3471BE572B0ACC006BF36767280436FA85F3608F0";
    private CandidateScope(string run) => Run = run;
    public string Run { get; }
    public string Database => "RAC_Candidate_" + Run;
    public string BootstrapLogin => "rac_bootstrap_" + Run;
    public string OwnerName => "racown_" + Run;
    public string ApiAlias => "rac-candidate-" + Run + "-api";
    public string WebAlias => "rac-candidate-" + Run + "-web";

    private static InvalidOperationException Rejected() =>
        new("Candidate bootstrap scope rejected.");

    public static CandidateScope Parse(string run)
    {
        if (run is null || !Guid.TryParseExact(run, "N", out var id) || id == Guid.Empty
            || !string.Equals(run, id.ToString("N"), StringComparison.Ordinal))
            throw Rejected();
        return new CandidateScope(run);
    }

    public static void DemandSecret(string password)
    {
        if (password is null || !Regex.IsMatch(password, @"\ARAC-Candidate![0-9a-f]{48}\z",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100))) throw Rejected();
    }

    public string MigrationConnectionString(string password)
    {
        DemandSecret(password);
        return new SqlConnectionStringBuilder
        {
            DataSource = "tcp:rac-candidate-sql-" + Run + ",1433",
            InitialCatalog = Database, UserID = BootstrapLogin, Password = password,
            Encrypt = SqlConnectionEncryptOption.Mandatory, TrustServerCertificate = false,
            IntegratedSecurity = false, PersistSecurityInfo = false, Pooling = false,
            ConnectTimeout = 10, ApplicationName = "RAC Candidate Bootstrap"
        }.ConnectionString;
    }

    public void DemandOwnedDatabase(string database, string? marker)
    {
        if (!string.Equals(database, Database, StringComparison.Ordinal)
            || !string.Equals(marker, Run, StringComparison.Ordinal)) throw Rejected();
    }

    public void DemandFreshDatabase(string database, string? marker, long userObjects)
    {
        DemandOwnedDatabase(database, marker);
        if (userObjects != 0) throw Rejected();
    }

    public static void DemandInventory(IReadOnlyList<string> migrationIds)
    {
        if (migrationIds is null || migrationIds.Count != 62 ||
            !string.Equals(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                string.Join("\n", migrationIds)))), InventorySha, StringComparison.Ordinal))
            throw Rejected();
    }

    public CandidateSeed BuildSeed(string migrationPassword, string ownerPassword)
    {
        DemandSecret(migrationPassword);
        DemandSecret(ownerPassword);
        if (string.Equals(migrationPassword, ownerPassword, StringComparison.Ordinal)) throw Rejected();
        const string reason = "Synthetic candidate startup: paused and risk locked";
        var owner = new RacUser
        {
            UserName = OwnerName, NormalizedUserName = OwnerName.ToUpperInvariant(),
            Role = RacRoles.Administrator, PasswordHash = string.Empty, Enabled = true
        };
        owner.PasswordHash = new PasswordHasher<RacUser>().HashPassword(owner, ownerPassword);
        var state = new RacSimulator(new RiskPolicy()).ExportState() with
        {
            Tick = 17, Running = false, RiskLocked = true, RiskMessage = reason, PendingEvents = []
        };
        return new CandidateSeed(owner,
            new SimulationCheckpoint { StateJson = JsonSerializer.Serialize(state), Tick = state.Tick },
            new RiskLock { Reason = reason },
            new PaperAccount { Running = false, RiskLocked = true, RiskReason = reason },
            new AuditEvent { EventType = "AUTH_BOOTSTRAP_SYNTHETIC", Description = "Synthetic isolated candidate owner." });
    }

    public void DemandEmptySeedTarget(string database, string? marker, IReadOnlyList<long> counts)
    {
        DemandOwnedDatabase(database, marker);
        if (counts is null || counts.Count != 9 || counts.Any(count => count != 0)) throw Rejected();
    }
}

public sealed record CandidateSeed(RacUser Owner, SimulationCheckpoint Checkpoint,
    RiskLock Lock, PaperAccount Paper, AuditEvent Audit);