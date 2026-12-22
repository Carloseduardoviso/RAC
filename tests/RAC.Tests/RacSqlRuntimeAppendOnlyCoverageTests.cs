using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacSqlRuntimeAppendOnlyCoverageTests
{
    private static readonly string[] RequiredTriggerTables =
    [
        "BrokerAccountMetadataEvents", "CollectiveMemoryReviews", "HumanScientificDecisions",
        "ImprovementDecisions", "ImprovementEvidenceIntegrity", "ImprovementTransitionAttestations", "ImprovementTransitionRequests",
        "IndependentResearchEvidence", "IndependentResearchFreezes", "IndependentReviewerDeclarations",
        "OrganizationComputeBudgetChanges", "OrganizationDepartmentEvents", "OrganizationEvaluationPolicyChanges",
        "OrganizationHumanApprovals", "OrganizationLeadershipDemandEvidence", "OrganizationLeadershipProposalEvidence",
        "OrganizationLifecycle", "OrganizationTrainingAssessments", "ScientificAssessments"
    ];

    private static string ConnectionString(string database) =>
        @"Server=(localdb)\MSSQLLocalDB;Database=" + database +
        ";Integrated Security=True;TrustServerCertificate=True;Connect Timeout=30;Pooling=False";

    private static async Task<string> ReadRoleAsync()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while(directory != null && !File.Exists(Path.Combine(directory.FullName,"deploy","sql","runtime-role.sql")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return await File.ReadAllTextAsync(Path.Combine(directory.FullName,"deploy","sql","runtime-role.sql"));
    }

    private static async Task Execute(SqlConnection connection,string statement)
    {
        await using var command = new SqlCommand(statement,connection){ CommandTimeout = 60 };
        await command.ExecuteNonQueryAsync();
    }
    private static async Task<object?> Scalar(SqlConnection connection,string statement)
    {
        await using var command = new SqlCommand(statement,connection){ CommandTimeout = 60 };
        return await command.ExecuteScalarAsync();
    }
    private static async Task AsRuntime(SqlConnection connection,Func<Task> action)
    {
        await Execute(connection,"EXECUTE AS USER = 'rac_role_probe';");
        try { await action(); }
        finally { await Execute(connection,"REVERT;"); }
    }
    private static async Task Denied(SqlConnection connection,string statement)
    {
        var error = await Assert.ThrowsAsync<SqlException>(() => Execute(connection,statement));
        Assert.Equal(229,error.Number);
    }

    [Fact]
    public async Task Role_and_probe_cover_every_append_only_table_and_future_conventional_trigger()
    {
        if(!OperatingSystem.IsWindows()) return;
        var database = "RAC_ROLE_ALL_AUDIT_" + Guid.NewGuid().ToString("N");
        var cs = ConnectionString(database);
        await using var db = new RacDbContext(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options);
        try
        {
            await db.Database.MigrateAsync();
            await using var connection = new SqlConnection(cs);
            await connection.OpenAsync();
            await Execute(connection,"CREATE TABLE rac.FutureAppendOnlyAudit (Id int NOT NULL);");
            await Execute(connection,"CREATE TRIGGER rac.TR_FutureAppendOnlyAudit_AppendOnly ON rac.FutureAppendOnlyAudit AFTER UPDATE, DELETE AS THROW 51020, 'Synthetic append-only audit.', 1;");
            var script = await ReadRoleAsync();

            var appendOnly = new List<string>();
            await using(var command = new SqlCommand(
                "SELECT DISTINCT t.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.triggers tr ON tr.parent_id=t.object_id WHERE s.name='rac' AND tr.name LIKE '%[_]AppendOnly' ORDER BY t.name",connection))
            await using(var reader = await command.ExecuteReaderAsync())
                while(await reader.ReadAsync()) appendOnly.Add(reader.GetString(0));
            Assert.All(RequiredTriggerTables, table => Assert.Contains(table,appendOnly));
            Assert.Contains("FutureAppendOnlyAudit",appendOnly);

            await Execute(connection,script);
            await Execute(connection,script); // idempotent
            await Execute(connection,"CREATE USER rac_role_probe WITHOUT LOGIN; ALTER ROLE rac_runtime ADD MEMBER rac_role_probe;");
            var message = Guid.NewGuid();
            var brokerAccount = Guid.NewGuid();
            var brokerOwner = Guid.NewGuid();
            await AsRuntime(connection,async () =>
            {
                await RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default);
                foreach(var table in appendOnly.Append("AgentMessages"))
                {
                    await using var command = new SqlCommand("""
                        SELECT HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT'),
                               HAS_PERMS_BY_NAME(@table,'OBJECT','INSERT'),
                               HAS_PERMS_BY_NAME(@table,'OBJECT','UPDATE'),
                               HAS_PERMS_BY_NAME(@table,'OBJECT','DELETE'),
                               HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER'),
                               HAS_PERMS_BY_NAME(@table,'OBJECT','CONTROL');
                        """,connection);
                    command.Parameters.AddWithValue("@table","rac.["+table+"]");
                    await using var reader = await command.ExecuteReaderAsync();
                    Assert.True(await reader.ReadAsync());
                    Assert.Equal(new[]{1,table=="BrokerAccountMetadataEvents"?0:1,0,0,0,0},Enumerable.Range(0,6).Select(reader.GetInt32).ToArray());
                }
                await Execute(connection,$"INSERT INTO rac.AgentMessages (Id,CorrelationId,Sender,Recipient,Kind,Content,CreatedUtc) VALUES ('{message:D}','{Guid.NewGuid():D}','rafael','carlos','Report','Synthetic stage02 evidence',SYSDATETIMEOFFSET());");
                await Denied(connection,$"UPDATE rac.AgentMessages SET Content='mutated' WHERE Id='{message:D}';");
                await Denied(connection,$"DELETE FROM rac.AgentMessages WHERE Id='{message:D}';");
                Assert.Equal("Synthetic stage02 evidence",await Scalar(connection,$"SELECT Content FROM rac.AgentMessages WHERE Id='{message:D}';"));
                await Denied(connection,"UPDATE rac.FutureAppendOnlyAudit SET Id=2;");
                await Denied(connection,"DELETE FROM rac.FutureAppendOnlyAudit;");
                await Execute(connection,$"INSERT INTO rac.BrokerAccountMetadata(AccountId,OwnerId,Provider,Environment,DisplayName,ReferenceCurrency,State,CreatedUtc,UpdatedUtc) VALUES ('{brokerAccount:D}','{brokerOwner:D}','BINANCE',1,'Synthetic restricted metadata','BRL',1,SYSUTCDATETIME(),SYSUTCDATETIME());");
                await Execute(connection,$"UPDATE rac.BrokerAccountMetadata SET DisplayName='Synthetic updated',UpdatedUtc=SYSUTCDATETIME() WHERE AccountId='{brokerAccount:D}';");
                Assert.Equal(2,await Scalar(connection,$"SELECT COUNT(*) FROM rac.BrokerAccountMetadataEvents WHERE AccountId='{brokerAccount:D}';"));
                Assert.Equal("UPDATED",await Scalar(connection,$"SELECT TOP(1) Operation FROM rac.BrokerAccountMetadataEvents WHERE AccountId='{brokerAccount:D}' ORDER BY Id DESC;"));
                await Denied(connection,$"INSERT INTO rac.BrokerAccountMetadataEvents(AccountId,OwnerId,Provider,Environment,Operation,DisplayName,ReferenceCurrency,State,RecordedUtc) VALUES ('{brokerAccount:D}','{brokerOwner:D}','BINANCE',1,'CREATED','Forged','BRL',1,SYSUTCDATETIME());");
                await Denied(connection,$"UPDATE rac.BrokerAccountMetadataEvents SET DisplayName='Forged' WHERE AccountId='{brokerAccount:D}';");
                await Denied(connection,$"DELETE FROM rac.BrokerAccountMetadataEvents WHERE AccountId='{brokerAccount:D}';");
                Assert.Equal(2,await Scalar(connection,$"SELECT COUNT(*) FROM rac.BrokerAccountMetadataEvents WHERE AccountId='{brokerAccount:D}';"));
                var ddl = await Assert.ThrowsAsync<SqlException>(() => Execute(connection,"CREATE TABLE rac.UnapprovedRuntimeDdl (Id int);"));
                Assert.Contains(ddl.Number,new[]{229,262});
            });

            // A column-level GRANT can override object-level DENY; startup must reject it.
            await Execute(connection,"GRANT UPDATE ON OBJECT::rac.AgentMessages (Content) TO rac_role_probe;");
            await AsRuntime(connection,async () =>
            {
                Assert.Equal(0,await Scalar(connection,"SELECT HAS_PERMS_BY_NAME('rac.AgentMessages','OBJECT','UPDATE','Content','COLUMN');"));
                await RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default);
            });
            // Grant to the same role to reproduce the SQL Server table-DENY/column-GRANT exception.
            await Execute(connection,"REVOKE UPDATE ON OBJECT::rac.AgentMessages (Content) FROM rac_role_probe;");
            await Execute(connection,"GRANT UPDATE ON OBJECT::rac.AgentMessages (Content) TO rac_runtime;");
            await AsRuntime(connection,async () =>
            {
                Assert.Equal(1,await Scalar(connection,"SELECT HAS_PERMS_BY_NAME('rac.AgentMessages','OBJECT','UPDATE','Content','COLUMN');"));
                await Assert.ThrowsAsync<InvalidOperationException>(() => RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default));
            });
            await Execute(connection,script);
            await Execute(connection,"REVOKE UPDATE, DELETE ON OBJECT::rac.FutureAppendOnlyAudit FROM rac_runtime;");
            await AsRuntime(connection,() => Assert.ThrowsAsync<InvalidOperationException>(() => RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default)));
            await Execute(connection,script);
            await AsRuntime(connection,() => RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default));

            await Execute(connection,"GRANT INSERT ON OBJECT::rac.BrokerAccountMetadataEvents TO rac_runtime;");
            await AsRuntime(connection,() => Assert.ThrowsAsync<InvalidOperationException>(() => RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default)));
            await Execute(connection,script);
            await AsRuntime(connection,() => RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default));
            await Execute(connection,"DISABLE TRIGGER rac.TR_BrokerAccountMetadata_IdentityAudit ON rac.BrokerAccountMetadata;");
            await AsRuntime(connection,() => Assert.ThrowsAsync<InvalidOperationException>(() => RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default)));
            var identityDisabled = await Assert.ThrowsAsync<SqlException>(() => Execute(connection,script));
            Assert.Equal(51000,identityDisabled.Number);
            await Execute(connection,"ENABLE TRIGGER rac.TR_BrokerAccountMetadata_IdentityAudit ON rac.BrokerAccountMetadata;");

            await Execute(connection,"DISABLE TRIGGER rac.TR_FutureAppendOnlyAudit_AppendOnly ON rac.FutureAppendOnlyAudit;");
            await AsRuntime(connection,() => Assert.ThrowsAsync<InvalidOperationException>(() => RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default)));
            var disabled = await Assert.ThrowsAsync<SqlException>(() => Execute(connection,script));
            Assert.Equal(51000,disabled.Number);
            await Execute(connection,"ENABLE TRIGGER rac.TR_FutureAppendOnlyAudit_AppendOnly ON rac.FutureAppendOnlyAudit;");
            // Migration history is read-only, including SQL Server's same-role column grant exception.
            await AsRuntime(connection,async () =>
            {
                Assert.Equal(0,await Scalar(connection,"SELECT HAS_PERMS_BY_NAME('dbo.__EFMigrationsHistory','OBJECT','UPDATE','MigrationId','COLUMN');"));
                await RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default);
            });
            // SQL Server stores only column exceptions when the column and object permission agree.
            Assert.Equal(0,await Scalar(connection,"SELECT COUNT(*) FROM sys.database_permissions WHERE major_id=OBJECT_ID('dbo.__EFMigrationsHistory') AND minor_id>0 AND grantee_principal_id=DATABASE_PRINCIPAL_ID('rac_runtime') AND permission_name='UPDATE' AND state IN ('G','W');"));
            await Execute(connection,"GRANT UPDATE ON OBJECT::dbo.__EFMigrationsHistory (MigrationId) TO rac_runtime;");
            await AsRuntime(connection,async () =>
            {
                Assert.Equal(0,await Scalar(connection,"SELECT HAS_PERMS_BY_NAME('dbo.__EFMigrationsHistory','OBJECT','UPDATE');"));
                Assert.Equal(1,await Scalar(connection,"SELECT HAS_PERMS_BY_NAME('dbo.__EFMigrationsHistory','OBJECT','UPDATE','MigrationId','COLUMN');"));
                await Assert.ThrowsAsync<InvalidOperationException>(() => RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default));
            });
            await Execute(connection,script);
            await AsRuntime(connection,async () =>
            {
                Assert.Equal(0,await Scalar(connection,"SELECT HAS_PERMS_BY_NAME('dbo.__EFMigrationsHistory','OBJECT','UPDATE','MigrationId','COLUMN');"));
                await RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default);
            });
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public async Task Explicitly_required_schema_rejects_partial_legacy_layout_before_creating_role()
    {
        if(!OperatingSystem.IsWindows()) return;
        var database = "RAC_ROLE_PARTIAL_AUDIT_" + Guid.NewGuid().ToString("N");
        await using var admin = new SqlConnection(ConnectionString("master"));
        await admin.OpenAsync();
        await Execute(admin,$"CREATE DATABASE [{database}];");
        try
        {
            await using var connection = new SqlConnection(ConnectionString(database));
            await connection.OpenAsync();
            await Execute(connection,"CREATE SCHEMA rac AUTHORIZATION dbo;");
            foreach(var table in new[]{"ImprovementDecisions","ImprovementTransitionRequests","ImprovementTransitionAttestations",
                "ImprovementEvidenceIntegrity","IndependentResearchFreezes","IndependentResearchEvidence","OrganizationLifecycle","CollectiveMemoryReviews"})
            {
                await Execute(connection,$"CREATE TABLE rac.[{table}] (Id int NOT NULL);");
                await Execute(connection,$"CREATE TRIGGER rac.[TR_{table}_AppendOnly] ON rac.[{table}] AFTER UPDATE, DELETE AS THROW 51020, 'Synthetic audit.', 1;");
            }
            await Execute(connection,"CREATE TABLE rac.AgentMessages (Id int NOT NULL); CREATE TABLE dbo.__EFMigrationsHistory (MigrationId nvarchar(150) NOT NULL);");
            var script = await ReadRoleAsync();
            var failure = await Assert.ThrowsAsync<SqlException>(() => Execute(connection,script));
            Assert.Equal(51000,failure.Number);
            Assert.Equal(DBNull.Value,await Scalar(connection,"SELECT DATABASE_PRINCIPAL_ID('rac_runtime');"));

            // Even if the old profile is manually provisioned on this disposable DB, the new
            // preflight detects that required migrated audit objects are missing.
            await Execute(connection,"CREATE ROLE rac_runtime AUTHORIZATION dbo; CREATE USER rac_role_probe WITHOUT LOGIN; ALTER ROLE rac_runtime ADD MEMBER rac_role_probe; GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::rac TO rac_runtime; GRANT SELECT ON dbo.__EFMigrationsHistory TO rac_runtime; DENY INSERT, UPDATE, DELETE ON dbo.__EFMigrationsHistory TO rac_runtime;");
            foreach(var table in new[]{"ImprovementDecisions","ImprovementTransitionRequests","ImprovementTransitionAttestations",
                "ImprovementEvidenceIntegrity","IndependentResearchFreezes","IndependentResearchEvidence","OrganizationLifecycle","CollectiveMemoryReviews","AgentMessages"})
                await Execute(connection,$"DENY UPDATE, DELETE ON OBJECT::rac.[{table}] TO rac_runtime;");
            await AsRuntime(connection,() => Assert.ThrowsAsync<InvalidOperationException>(() => RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default)));
        }
        finally
        {
            await Execute(admin,$"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}];");
        }
    }
}
