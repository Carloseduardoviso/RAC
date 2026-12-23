using System.Data;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Infrastructure;

internal static class UpgradeFixture
{
    private const string Instance=@"(localdb)\MSSQLLocalDB";
    private static string ConnectionString(string database)=>new SqlConnectionStringBuilder
    {
        DataSource=Instance,InitialCatalog=database,IntegratedSecurity=true,Pooling=false,
        Encrypt=SqlConnectionEncryptOption.Mandatory,TrustServerCertificate=true,ConnectTimeout=15,
        ApplicationName="RAC-Synthetic-ForwardUpgrade"
    }.ConnectionString;
    internal static async Task Execute(SqlConnection connection,string sql)
    {
        await using var cmd=new SqlCommand(sql,connection){CommandTimeout=120};
        await cmd.ExecuteNonQueryAsync();
    }
    internal static async Task<object?> Scalar(SqlConnection connection,string sql)
    {
        await using var cmd=new SqlCommand(sql,connection){CommandTimeout=30};
        return await cmd.ExecuteScalarAsync();
    }
    private static async Task<string[]> History(SqlConnection connection)
    {
        var result=new List<string>();
        await using var cmd=new SqlCommand("SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;",connection);
        await using var reader=await cmd.ExecuteReaderAsync();
        while(await reader.ReadAsync())result.Add(reader.GetString(0));
        return result.ToArray();
    }
    internal static async Task AssertHistory(SqlConnection connection,int count,string expectedDigest)
    {
        var ids=await History(connection);
        if(ids.Length!=count||ForwardPlan.HashIds(ids)!=expectedDigest)
            throw new InvalidOperationException("Migration history guard mismatch.");
    }
    private static async Task<string> PermissionSnapshot(SqlConnection connection)
    {
        var rows=new List<string>();
        await using var cmd=new SqlCommand("""
            SELECT CONCAT(class,':',major_id,':',minor_id,':',state,':',permission_name)
            FROM sys.database_permissions
            WHERE grantee_principal_id=DATABASE_PRINCIPAL_ID('rac_runtime')
            ORDER BY class,major_id,minor_id,state,permission_name;
            """,connection);
        await using var reader=await cmd.ExecuteReaderAsync();
        while(await reader.ReadAsync())rows.Add(reader.GetString(0));
        return ForwardPlan.HashIds(rows);
    }
    internal static async Task AsRuntime(SqlConnection connection,Func<Task> action,bool copiedRuntime=false)
    {
        await Execute(connection,copiedRuntime?"EXECUTE AS USER = 'rac_api_runtime';":"EXECUTE AS USER = 'rac_upgrade_runtime';");
        try{await action();}
        finally{await Execute(connection,"REVERT;");}
    }
    private static readonly string[] NewObjects =
    [
        "rac.UserSessions","rac.OrganizationLeadershipDemandEvidence","rac.OrganizationDepartments",
        "rac.OrganizationDepartmentAssignments","rac.OrganizationDepartmentEvents",
        "rac.OrganizationTrainingAssessments","rac.OrganizationLeadershipProposalEvidence",
        "rac.BrokerAccountMetadata","rac.BrokerAccountMetadataEvents",
        "dbo.RacAgentEventOutboxCheckpoint","rac_catalog.InstrumentRevisions","rac.BrainDepartmentGraphReceipts"
    ];
    internal static async Task AssertNewObjects(SqlConnection connection,bool expected,int target)
    {
        foreach(var name in NewObjects)
        {
            await using var cmd=new SqlCommand("SELECT CASE WHEN OBJECT_ID(@name,'U') IS NULL THEN 0 ELSE 1 END;",connection);
            cmd.Parameters.Add("@name",SqlDbType.NVarChar,256).Value=name;
            if(Convert.ToInt32(await cmd.ExecuteScalarAsync())!=(expected?1:0))
                throw new InvalidOperationException("Forward object inventory mismatch.");
        }
        var nomination=await Scalar(connection,"SELECT CASE WHEN OBJECT_ID(N'rac.BrainLessonReferenceNominations','U') IS NULL THEN 0 ELSE 1 END;");
        if(Convert.ToInt32(nomination)!=((target==59&&expected)?1:0))
            throw new InvalidOperationException("Versioned nomination object mismatch.");
    }
    internal static async Task VerifyNewRuntime(SqlConnection connection,int target,bool copiedRuntime=false)
    {
        if(target==59)
        {
            var trigger=await Scalar(connection,"""
                SELECT CASE WHEN COUNT(DISTINCT e.type_desc)=2 THEN 1 ELSE 0 END
                FROM sys.triggers t JOIN sys.trigger_events e ON e.object_id=t.object_id
                WHERE t.name=N'TR_BrainLessonReferenceNominations_AppendOnly'
                  AND t.parent_id=OBJECT_ID(N'rac.BrainLessonReferenceNominations','U')
                  AND t.is_disabled=0 AND t.is_instead_of_trigger=1 AND e.type_desc IN ('UPDATE','DELETE');
                """);
            if(Convert.ToInt32(trigger)!=1)throw new InvalidOperationException("Nomination trigger pair mismatch.");
        }
        await AsRuntime(connection,async()=>
        {
            await RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default);
            foreach(var name in new[]{"rac_catalog.InstrumentRevisions","dbo.RacAgentEventOutboxCheckpoint"})
            {
                await using var cmd=new SqlCommand("""
                    SELECT COALESCE(HAS_PERMS_BY_NAME(@name,'OBJECT','SELECT'),0),
                           COALESCE(HAS_PERMS_BY_NAME(@name,'OBJECT','INSERT'),0),
                           COALESCE(HAS_PERMS_BY_NAME(@name,'OBJECT','UPDATE'),0),
                           COALESCE(HAS_PERMS_BY_NAME(@name,'OBJECT','DELETE'),0),
                           COALESCE(HAS_PERMS_BY_NAME(@name,'OBJECT','ALTER'),0),
                           COALESCE(HAS_PERMS_BY_NAME(@name,'OBJECT','CONTROL'),0);
                    """,connection);
                cmd.Parameters.Add("@name",SqlDbType.NVarChar,256).Value=name;
                await using var reader=await cmd.ExecuteReaderAsync();
                if(!await reader.ReadAsync()||Enumerable.Range(0,6).Any(i=>reader.GetInt32(i)!=0))
                    throw new InvalidOperationException("Unapproved archive/outbox permission.");
            }
            if(target==59)
            {
                var permissions=await Scalar(connection,"""
                    SELECT CASE WHEN HAS_PERMS_BY_NAME('rac.BrainLessonReferenceNominations','OBJECT','SELECT')=1
                    AND HAS_PERMS_BY_NAME('rac.BrainLessonReferenceNominations','OBJECT','INSERT')=1
                    AND HAS_PERMS_BY_NAME('rac.BrainLessonReferenceNominations','OBJECT','UPDATE')=0
                    AND HAS_PERMS_BY_NAME('rac.BrainLessonReferenceNominations','OBJECT','DELETE')=0
                    AND HAS_PERMS_BY_NAME('rac.BrainLessonReferenceNominations','OBJECT','ALTER')=0 THEN 1 ELSE 0 END;
                    """);
                if(Convert.ToInt32(permissions)!=1)throw new InvalidOperationException("Nomination ACL mismatch.");
            }
            // Session CRUD is needed by the new auth layer, while DDL remains denied.
            var sessions=await Scalar(connection,"SELECT CASE WHEN HAS_PERMS_BY_NAME('rac.UserSessions','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('rac.UserSessions','OBJECT','INSERT')=1 AND HAS_PERMS_BY_NAME('rac.UserSessions','OBJECT','UPDATE')=1 AND HAS_PERMS_BY_NAME('rac.UserSessions','OBJECT','DELETE')=1 AND HAS_PERMS_BY_NAME('rac.UserSessions','OBJECT','ALTER')=0 THEN 1 ELSE 0 END;");
            if(sessions is not int value||value!=1)throw new InvalidOperationException("Session runtime permission mismatch.");
        },copiedRuntime);
    }

    internal static async Task<int> Run(ForwardArtifact artifact,int target=58)
    {
        if(!OperatingSystem.IsWindows()||target is not (58 or 59)||artifact.Batches.Count!=target-49)return 2;
        var targetDigest=target==59?ForwardPlan.CompleteDigest59:ForwardPlan.CompleteDigest;
        ForwardPlan.VerifySqlDigest(artifact.Sql,target);
        var run=Guid.NewGuid().ToString("N");
        var database="RAC_UPGRADE_DRILL_"+run;
        if(database.Length!=50||!database.StartsWith("RAC_UPGRADE_DRILL_",StringComparison.Ordinal))return 2;
        await using var master=new SqlConnection(ConnectionString("master"));
        await using var connection=new SqlConnection(ConnectionString(database));
        var created=false;var marked=false;var cleanup=false;var success=false;var databaseId=0;
        var phase="CONNECT_LOCALDB";
        async Task AssertLocal(SqlConnection sql)
        {
            if(Convert.ToInt32(await Scalar(sql,"SELECT CAST(SERVERPROPERTY('IsLocalDB') AS int);"))!=1)
                throw new InvalidOperationException("LocalDB-only guard.");
        }
        async Task AssertOwned()
        {
            if(!string.Equals(await Scalar(connection,"SELECT DB_NAME();") as string,database,StringComparison.Ordinal)||
                Convert.ToInt32(await Scalar(connection,"SELECT DB_ID();"))!=databaseId||
                !string.Equals(await Scalar(connection,"SELECT CONVERT(nvarchar(64),value) FROM sys.extended_properties WHERE class=0 AND name=N'RacUpgradeOwner';") as string,run,StringComparison.Ordinal))
                throw new InvalidOperationException("GUID DB ownership mismatch.");
        }
        async Task Rollback()
        {
            await Execute(connection,"IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;");
        }
        async Task Apply(bool intentionallyRollback)
        {
            await AssertOwned();
            await AssertHistory(connection,49,ForwardPlan.BaselineDigest);
            await Execute(connection,"BEGIN TRANSACTION;");
            try
            {
                foreach(var batch in artifact.Batches)
                {
                    phase="FORWARD_"+batch.Id;
                    await Execute(connection,batch.Sql);
                    if(Convert.ToInt32(await Scalar(connection,"SELECT @@TRANCOUNT;"))!=1 ||
                       Convert.ToInt32(await Scalar(connection,"SELECT XACT_STATE();"))!=1)
                        throw new InvalidOperationException("Outer transaction escaped.");
                }
                phase="ROLE_PROFILE_V2";
                await Execute(connection,artifact.RoleSql);
                if(Convert.ToInt32(await Scalar(connection,"SELECT @@TRANCOUNT;"))!=1 ||
                   Convert.ToInt32(await Scalar(connection,"SELECT XACT_STATE();"))!=1)
                    throw new InvalidOperationException("Role script escaped outer transaction.");
                await AssertHistory(connection,target,targetDigest);
                await AssertNewObjects(connection,true,target);
                await VerifyNewRuntime(connection,target);
                if(intentionallyRollback)
                {
                    // Synthetic injected failure after all schema/ACL changes, before commit.
                    phase="INJECTED_ROLLBACK";
                    await Rollback();
                }
                else await Execute(connection,"COMMIT TRANSACTION;");
            }
            catch{await Rollback();throw;}
        }
        try
        {
            await master.OpenAsync();
            await AssertLocal(master);
            phase="CREATE_GUID";
            if(await Scalar(master,$"SELECT DB_ID(N'{database}');") is not DBNull)
                throw new InvalidOperationException("GUID database collision.");
            await Execute(master,$"CREATE DATABASE [{database}];");
            created=true;
            databaseId=Convert.ToInt32(await Scalar(master,$"SELECT DB_ID(N'{database}');"));
            if(databaseId<=4)throw new InvalidOperationException("Unexpected GUID database id.");
            await connection.OpenAsync();
            if(connection.Database!=database || Convert.ToInt32(await Scalar(connection,"SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0;"))!=0)
                throw new InvalidOperationException("Expected fresh empty GUID database.");
            await Execute(connection,$"EXEC sys.sp_addextendedproperty @name=N'RacUpgradeOwner',@value=N'{run}';");
            marked=true;
            await AssertOwned();
            phase="MIGRATE_SYNTHETIC_BASELINE";
            await using(var db=new RacDbContext(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(ConnectionString(database)).Options))
                await db.GetService<IMigrator>().MigrateAsync(ForwardPlan.Baseline);
            await AssertOwned();
            await AssertHistory(connection,49,ForwardPlan.BaselineDigest);
            await AssertNewObjects(connection,false,target);
            Console.WriteLine("BASELINE_HISTORY=49 NEW_OBJECTS=0");
            phase="SYNTHETIC_LEGACY_ROLE";
            // Example of a legacy role for this fixture only; not a copy of real ACLs.
            await Execute(connection,"""
                CREATE ROLE rac_runtime AUTHORIZATION dbo;
                GRANT SELECT,INSERT,UPDATE,DELETE ON SCHEMA::rac TO rac_runtime;
                GRANT SELECT ON OBJECT::dbo.__EFMigrationsHistory TO rac_runtime;
                DENY INSERT,UPDATE,DELETE ON OBJECT::dbo.__EFMigrationsHistory TO rac_runtime;
                DENY UPDATE,DELETE ON OBJECT::rac.AgentMessages TO rac_runtime;
                CREATE USER rac_upgrade_runtime WITHOUT LOGIN;
                ALTER ROLE rac_runtime ADD MEMBER rac_upgrade_runtime;
                """);
            var permissionBefore=await PermissionSnapshot(connection);
            var baselineRejected=false;
            await AsRuntime(connection,async()=>
            {
                try{await RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default);}
                catch(InvalidOperationException){baselineRejected=true;}
            });
            if(!baselineRejected)throw new InvalidOperationException("V2 unexpectedly accepted baseline.");
            Console.WriteLine("BASELINE_PROFILE_V2_REJECTED=true");
            await Apply(true);
            await AssertHistory(connection,49,ForwardPlan.BaselineDigest);
            await AssertNewObjects(connection,false,target);
            if(await PermissionSnapshot(connection)!=permissionBefore)
                throw new InvalidOperationException("Rollback ACL drift.");
            Console.WriteLine("ROLLBACK_HISTORY=49 NEW_OBJECTS=0 ACL_UNCHANGED=true");
            await Apply(false);
            await AssertHistory(connection,target,targetDigest);
            await AssertNewObjects(connection,true,target);
            await VerifyNewRuntime(connection,target);
            Console.WriteLine($"COMMIT_HISTORY={target} FORWARD={target-49} PROFILE_V2=true CATALOG_OUTBOX_DENIED=true SESSION_CRUD=true");
            if(target==59)Console.WriteLine("NOMINATION_TRIGGER_UPDATE_DELETE_ENABLED=true NOMINATION_RUNTIME_UPDATE_DELETE_DENIED=true");
            success=true;
        }
        catch(SqlException ex)
        {
            foreach(SqlError error in ex.Errors)
                Console.WriteLine($"FIXTURE_SQL_ERROR stage={phase} number={error.Number} line={error.LineNumber}");
        }
        catch(Exception ex){Console.WriteLine($"FIXTURE_FAILED stage={phase} type={ex.GetType().Name}");}
        finally
        {
            if(created)
            {
                try
                {
                    if(!marked)throw new InvalidOperationException("Ownership marker not established.");
                    if(connection.State!=ConnectionState.Open)await connection.OpenAsync();
                    await Rollback();
                    await AssertOwned();
                    await connection.CloseAsync();
                    await AssertLocal(master);
                    if(Convert.ToInt32(await Scalar(master,$"SELECT DB_ID(N'{database}');"))!=databaseId)
                        throw new InvalidOperationException("Cleanup database identity mismatch.");
                    await Execute(master,$"DROP DATABASE [{database}];");
                    cleanup=await Scalar(master,$"SELECT DB_ID(N'{database}');") is DBNull;
                }
                catch{Console.WriteLine($"CLEANUP_BLOCKED run={run}");}
            }else cleanup=true;
            Console.WriteLine($"FIXTURE_END run={run} success={success} cleanup={cleanup} LocalDbOnly=true");
        }
        return success&&cleanup?0:3;
    }
}
