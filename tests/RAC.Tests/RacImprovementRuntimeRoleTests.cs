using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacImprovementRuntimeRoleTests
{
    [Fact]
    public async Task Runtime_role_cannot_modify_append_only_improvement_history()
    {
        if (!OperatingSystem.IsWindows()) return;
        var connectionString = @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ROLE_AUDIT_" +
            Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True;Connect Timeout=10";
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(connectionString).Options;
        await using var db = new RacDbContext(options);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "deploy", "sql", "runtime-role.sql")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        var script = await File.ReadAllTextAsync(Path.Combine(directory.FullName, "deploy", "sql", "runtime-role.sql"), ct);
        try
        {
            await db.Database.MigrateAsync(ct);
            await using var sql = new SqlConnection(connectionString);
            await sql.OpenAsync(ct);
            await using var command = sql.CreateCommand();
            command.CommandText = script;
            await command.ExecuteNonQueryAsync(ct);
            await command.ExecuteNonQueryAsync(ct); // idempotent
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(sql, ct));
            command.CommandText = "CREATE USER rac_role_probe WITHOUT LOGIN; ALTER ROLE rac_runtime ADD MEMBER rac_role_probe;";
            await command.ExecuteNonQueryAsync(ct);
            command.CommandText = "EXECUTE AS USER = 'rac_role_probe';";
            await command.ExecuteNonQueryAsync(ct);
            try
            {
                await RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(sql, ct);
                // Execute the same EF migration-history check used by the runtime API.
                var restrictedOptions = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(sql).Options;
                await using (var restricted = new RacDbContext(restrictedOptions))
                {
                    Assert.NotEmpty(await restricted.Database.GetAppliedMigrationsAsync(ct));
                    Assert.Empty(await restricted.Database.GetPendingMigrationsAsync(ct));
                    Assert.Equal(0, await restricted.SimulationCheckpoints.CountAsync(ct));
                }

                command.CommandText = "SELECT HAS_PERMS_BY_NAME('dbo.__EFMigrationsHistory','OBJECT','SELECT'), " +
                    "HAS_PERMS_BY_NAME('dbo.__EFMigrationsHistory','OBJECT','INSERT'), " +
                    "HAS_PERMS_BY_NAME('dbo.__EFMigrationsHistory','OBJECT','UPDATE'), " +
                    "HAS_PERMS_BY_NAME('dbo.__EFMigrationsHistory','OBJECT','DELETE'), " +
                    "HAS_PERMS_BY_NAME('dbo.__EFMigrationsHistory','OBJECT','ALTER'), " +
                    "HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE'), " +
                    "HAS_PERMS_BY_NAME('rac','SCHEMA','ALTER');";
                await using (var permissions = await command.ExecuteReaderAsync(ct))
                {
                    Assert.True(await permissions.ReadAsync(ct));
                    Assert.Equal(1, permissions.GetInt32(0));
                    for (var i = 1; i <= 6; i++) Assert.Equal(0, permissions.GetInt32(i));
                }
                foreach (var table in new[] { "ImprovementDecisions", "ImprovementTransitionRequests",
                    "ImprovementTransitionAttestations", "ImprovementEvidenceIntegrity", "IndependentResearchFreezes", "IndependentResearchEvidence", "OrganizationLifecycle", "CollectiveMemoryReviews" })
                {
                    command.CommandText = "SELECT HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT'), " +
                        "HAS_PERMS_BY_NAME(@table,'OBJECT','INSERT'), HAS_PERMS_BY_NAME(@table,'OBJECT','UPDATE'), " +
                        "HAS_PERMS_BY_NAME(@table,'OBJECT','DELETE'), HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER');";
                    command.Parameters.Clear();
                    command.Parameters.AddWithValue("@table", "rac." + table);
                    await using var reader = await command.ExecuteReaderAsync(ct);
                    Assert.True(await reader.ReadAsync(ct));
                    Assert.Equal(1, reader.GetInt32(0));
                    Assert.Equal(1, reader.GetInt32(1));
                    Assert.Equal(0, reader.GetInt32(2));
                    Assert.Equal(0, reader.GetInt32(3));
                    Assert.Equal(0, reader.GetInt32(4));
                }
            }
            finally
            {
                command.Parameters.Clear();
                command.CommandText = "REVERT;";
                await command.ExecuteNonQueryAsync(CancellationToken.None);
            }

            // A known overprivileged identity must fail even if it also belongs to rac_runtime.
            command.CommandText = "ALTER ROLE db_ddladmin ADD MEMBER rac_role_probe; EXECUTE AS USER = 'rac_role_probe';";
            await command.ExecuteNonQueryAsync(ct);
            try
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(sql, ct));
            }
            finally
            {
                command.CommandText = "REVERT;";
                await command.ExecuteNonQueryAsync(CancellationToken.None);
            }
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }
}
