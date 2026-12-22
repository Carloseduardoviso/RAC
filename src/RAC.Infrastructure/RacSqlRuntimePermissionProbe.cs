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
            DECLARE @protected TABLE (table_name sysname PRIMARY KEY, requires_trigger bit NOT NULL);
            -- Profile v2: required migration contract; keep synchronized with deploy/sql/runtime-role.sql.
            INSERT @protected VALUES
                (N'BrokerAccountMetadataEvents',1), (N'CollectiveMemoryReviews',1), (N'HumanScientificDecisions',1),
                (N'ImprovementDecisions',1), (N'ImprovementEvidenceIntegrity',1),
                (N'ImprovementTransitionAttestations',1), (N'ImprovementTransitionRequests',1),
                (N'IndependentResearchEvidence',1), (N'IndependentResearchFreezes',1),
                (N'IndependentReviewerDeclarations',1), (N'OrganizationComputeBudgetChanges',1),
                (N'OrganizationDepartmentEvents',1), (N'OrganizationEvaluationPolicyChanges',1),
                (N'OrganizationHumanApprovals',1), (N'OrganizationLeadershipDemandEvidence',1),
                (N'OrganizationLeadershipProposalEvidence',1), (N'OrganizationLifecycle',1),
                (N'OrganizationTrainingAssessments',1), (N'ScientificAssessments',1),
                (N'AgentMessages',0);
            INSERT @protected (table_name,requires_trigger)
            SELECT DISTINCT t.name,1
            FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
                JOIN sys.triggers tr ON tr.parent_id=t.object_id
            WHERE s.name=N'rac' AND tr.name LIKE N'%[_]AppendOnly'
              AND NOT EXISTS (SELECT 1 FROM @protected p WHERE p.table_name=t.name);
            UPDATE p SET requires_trigger=1
            FROM @protected p
            WHERE EXISTS (SELECT 1 FROM sys.triggers tr WHERE tr.parent_id=OBJECT_ID(N'rac.'+QUOTENAME(p.table_name),N'U')
                AND tr.name LIKE N'%[_]AppendOnly');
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
                        ('dbo.__EFMigrationsHistory', 'OBJECT', 'ALTER', 0),
                        ('dbo.__EFMigrationsHistory', 'OBJECT', 'CONTROL', 0),
                        ('dbo.__EFMigrationsHistory', 'OBJECT', 'TAKE OWNERSHIP', 0)
                    ) AS p(entity_name, entity_class, permission_name, expected)
                    WHERE COALESCE(HAS_PERMS_BY_NAME(p.entity_name, p.entity_class, p.permission_name), -1) <> p.expected
                )
                AND NOT EXISTS (
                    SELECT 1
                    FROM @protected p
                    CROSS APPLY (SELECT N'rac.'+QUOTENAME(p.table_name) AS entity_name) AS a
                    WHERE OBJECT_ID(a.entity_name,N'U') IS NULL
                       OR (p.requires_trigger=1 AND NOT EXISTS (
                           SELECT 1 FROM sys.triggers tr
                           WHERE tr.parent_id=OBJECT_ID(a.entity_name,N'U')
                             AND tr.name=N'TR_'+p.table_name+N'_AppendOnly'
                             AND tr.is_disabled=0
                             AND EXISTS (SELECT 1 FROM sys.trigger_events e WHERE e.object_id=tr.object_id AND e.type_desc=N'UPDATE')
                             AND EXISTS (SELECT 1 FROM sys.trigger_events e WHERE e.object_id=tr.object_id AND e.type_desc=N'DELETE')
                       ))
                       OR COALESCE(HAS_PERMS_BY_NAME(a.entity_name, 'OBJECT', 'SELECT'), -1) <> 1
                       OR COALESCE(HAS_PERMS_BY_NAME(a.entity_name, 'OBJECT', 'INSERT'), -1) <> CASE WHEN p.table_name=N'BrokerAccountMetadataEvents' THEN 0 ELSE 1 END
                       OR COALESCE(HAS_PERMS_BY_NAME(a.entity_name, 'OBJECT', 'UPDATE'), -1) <> 0
                       OR COALESCE(HAS_PERMS_BY_NAME(a.entity_name, 'OBJECT', 'DELETE'), -1) <> 0
                       OR COALESCE(HAS_PERMS_BY_NAME(a.entity_name, 'OBJECT', 'ALTER'), -1) <> 0
                       OR COALESCE(HAS_PERMS_BY_NAME(a.entity_name, 'OBJECT', 'CONTROL'), -1) <> 0
                       OR COALESCE(HAS_PERMS_BY_NAME(a.entity_name, 'OBJECT', 'TAKE OWNERSHIP'), -1) <> 0
                       OR EXISTS (
                           SELECT 1 FROM sys.columns c
                           WHERE c.object_id=OBJECT_ID(a.entity_name,N'U')
                             AND COALESCE(HAS_PERMS_BY_NAME(a.entity_name,'OBJECT','UPDATE',c.name,'COLUMN'),-1)<>0
                       )
                )
                AND NOT EXISTS (
                    SELECT 1 FROM sys.columns c
                    WHERE c.object_id=OBJECT_ID(N'dbo.__EFMigrationsHistory',N'U')
                      AND COALESCE(HAS_PERMS_BY_NAME('dbo.__EFMigrationsHistory','OBJECT','UPDATE',c.name,'COLUMN'),-1)<>0
                )
                AND EXISTS (
                    SELECT 1 FROM sys.triggers tr
                    WHERE tr.parent_id=OBJECT_ID(N'rac.BrokerAccountMetadata',N'U')
                      AND tr.name=N'TR_BrokerAccountMetadata_IdentityAudit' AND tr.is_disabled=0
                      AND EXISTS (SELECT 1 FROM sys.trigger_events e WHERE e.object_id=tr.object_id AND e.type_desc=N'INSERT')
                      AND EXISTS (SELECT 1 FROM sys.trigger_events e WHERE e.object_id=tr.object_id AND e.type_desc=N'UPDATE')
                      AND EXISTS (SELECT 1 FROM sys.trigger_events e WHERE e.object_id=tr.object_id AND e.type_desc=N'DELETE')
                )
                AND COALESCE(HAS_PERMS_BY_NAME('rac.BrokerAccountMetadata','OBJECT','SELECT'),-1)=1
                AND COALESCE(HAS_PERMS_BY_NAME('rac.BrokerAccountMetadata','OBJECT','INSERT'),-1)=1
                AND COALESCE(HAS_PERMS_BY_NAME('rac.BrokerAccountMetadata','OBJECT','UPDATE'),-1)=1
                AND COALESCE(HAS_PERMS_BY_NAME('rac.BrokerAccountMetadata','OBJECT','ALTER'),-1)=0
                AND COALESCE(HAS_PERMS_BY_NAME('rac.BrokerAccountMetadata','OBJECT','CONTROL'),-1)=0
                AND COALESCE(HAS_PERMS_BY_NAME('rac.BrokerAccountMetadata','OBJECT','TAKE OWNERSHIP'),-1)=0
                THEN 1 ELSE 0 END;
            """;
        if (await command.ExecuteScalarAsync(ct) is not int result || result != 1)
            throw new InvalidOperationException("Protected SQL runtime permissions do not match the required profile.");
    }
}
