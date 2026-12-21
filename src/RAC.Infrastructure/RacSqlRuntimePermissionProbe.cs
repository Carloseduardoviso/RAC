using Microsoft.Data.SqlClient;

namespace RAC.Infrastructure;

// Read-only startup check. The administrative provisioning procedure remains separate.
public static class RacSqlRuntimePermissionProbe
{
    public static async Task ValidateAsync(string connectionString)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(timeout.Token);
            await ValidateOpenConnectionAsync(connection, timeout.Token);
        }
        catch (Exception ex) when (ex is SqlException or OperationCanceledException)
        {
            // Do not include server names, login names, connection details or credentials.
            throw new InvalidOperationException("Protected SQL runtime connection or permission verification failed.");
        }
    }

    public static async Task ValidateOpenConnectionAsync(SqlConnection connection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 10;
        command.CommandText = """
            SELECT CASE WHEN IS_ROLEMEMBER('rac_runtime') = 1
                AND IS_ROLEMEMBER('db_owner') = 0
                AND IS_ROLEMEMBER('db_ddladmin') = 0
                AND IS_ROLEMEMBER('db_securityadmin') = 0
                AND IS_ROLEMEMBER('db_accessadmin') = 0
                AND IS_ROLEMEMBER('db_backupoperator') = 0
                AND IS_ROLEMEMBER('db_datawriter') = 0
                AND NOT EXISTS (
                    SELECT 1
                    FROM (VALUES
                        (DB_NAME(), 'DATABASE', 'CONTROL', 0),
                        (DB_NAME(), 'DATABASE', 'CREATE TABLE', 0),
                        (DB_NAME(), 'DATABASE', 'ALTER ANY USER', 0),
                        (DB_NAME(), 'DATABASE', 'ALTER ANY ROLE', 0),
                        (DB_NAME(), 'DATABASE', 'ALTER ANY SCHEMA', 0),
                        ('rac', 'SCHEMA', 'ALTER', 0),
                        ('rac', 'SCHEMA', 'SELECT', 1),
                        ('rac', 'SCHEMA', 'INSERT', 1),
                        ('rac', 'SCHEMA', 'UPDATE', 1),
                        ('rac', 'SCHEMA', 'DELETE', 1),
                        ('dbo.__EFMigrationsHistory', 'OBJECT', 'SELECT', 1),
                        ('dbo.__EFMigrationsHistory', 'OBJECT', 'INSERT', 0),
                        ('dbo.__EFMigrationsHistory', 'OBJECT', 'UPDATE', 0),
                        ('dbo.__EFMigrationsHistory', 'OBJECT', 'DELETE', 0),
                        ('dbo.__EFMigrationsHistory', 'OBJECT', 'ALTER', 0)
                    ) AS p(entity_name, entity_class, permission_name, expected)
                    WHERE COALESCE(HAS_PERMS_BY_NAME(p.entity_name, p.entity_class, p.permission_name), -1) <> p.expected
                )
                AND NOT EXISTS (
                    SELECT 1
                    FROM (VALUES
                        ('rac.ImprovementDecisions'), ('rac.ImprovementTransitionRequests'),
                        ('rac.ImprovementTransitionAttestations'), ('rac.ImprovementEvidenceIntegrity'),
                        ('rac.IndependentResearchFreezes'), ('rac.IndependentResearchEvidence'),
                        ('rac.OrganizationLifecycle'), ('rac.CollectiveMemoryReviews')
                    ) AS a(entity_name)
                    WHERE COALESCE(HAS_PERMS_BY_NAME(a.entity_name, 'OBJECT', 'SELECT'), -1) <> 1
                       OR COALESCE(HAS_PERMS_BY_NAME(a.entity_name, 'OBJECT', 'INSERT'), -1) <> 1
                       OR COALESCE(HAS_PERMS_BY_NAME(a.entity_name, 'OBJECT', 'UPDATE'), -1) <> 0
                       OR COALESCE(HAS_PERMS_BY_NAME(a.entity_name, 'OBJECT', 'DELETE'), -1) <> 0
                       OR COALESCE(HAS_PERMS_BY_NAME(a.entity_name, 'OBJECT', 'ALTER'), -1) <> 0
                )
                THEN 1 ELSE 0 END;
            """;
        if (await command.ExecuteScalarAsync(ct) is not int result || result != 1)
            throw new InvalidOperationException("Protected SQL runtime permissions do not match the required profile.");
    }
}
