using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Infrastructure;

// Only a fresh synthetic GUID LocalDB fixture. Never accepts a DB name, SQL text or connection from the caller.
internal static class GuidUpgradeTransport62
{
    private const string ModuleSha="62A30BBF8F752A338F71D9D338BAD3DA197684A2578F1283AEEC41B55979F089";
    private const string ProbeSha="432671EB142BB5F629E9A0760B7600655B38E9E43200D606E8779838C989BBAB";
    private const string Marker="RacGuidTransport62Owner";
    private static readonly HashSet<string> ExpectedNewObjects=new(StringComparer.Ordinal)
    {
        "rac.UserSessions","rac.OrganizationLeadershipDemandEvidence","rac.OrganizationDepartments",
        "rac.OrganizationDepartmentAssignments","rac.OrganizationDepartmentEvents","rac.OrganizationTrainingAssessments",
        "rac.OrganizationLeadershipProposalEvidence","rac.BrokerAccountMetadata","rac.BrokerAccountMetadataEvents",
        "dbo.RacAgentEventOutboxCheckpoint","rac_catalog.InstrumentRevisions","rac.BrainDepartmentGraphReceipts",
        "rac.BrainLessonReferenceNominations","dbo.RacLocalChecklistJob","rac_ai.LocalModelDraftRevisions",
        "rac_ai.KnowledgeAclDeclarations","rac_ai.KnowledgeAclReceiptEvents"
    };
    private static string ConnectionString(string db)=>new SqlConnectionStringBuilder
    {
        DataSource=GuidTransportIdentity.LocalInstance,InitialCatalog=db,IntegratedSecurity=true,Pooling=false,
        Encrypt=SqlConnectionEncryptOption.Mandatory,TrustServerCertificate=true,ConnectTimeout=10,
        ApplicationName="RAC-GUID-Transport62-Synthetic"
    }.ConnectionString;
    private static string Quote(string name)=>"["+name.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static async Task Exec(SqlConnection c,string sql)
    {
        await using var cmd=new SqlCommand(sql,c){CommandTimeout=120};
        await cmd.ExecuteNonQueryAsync();
    }
    private static async Task<object?> Scalar(SqlConnection c,string sql)
    {
        await using var cmd=new SqlCommand(sql,c){CommandTimeout=30};
        return await cmd.ExecuteScalarAsync();
    }
    private static async Task<int> Int(SqlConnection c,string sql)=>Convert.ToInt32(await Scalar(c,sql),CultureInfo.InvariantCulture);
    private static async Task<string[][]> Rows(SqlConnection c,string sql)
    {
        await using var cmd=new SqlCommand(sql,c){CommandTimeout=30};
        await using var reader=await cmd.ExecuteReaderAsync();
        var output=new List<string[]>();
        while(await reader.ReadAsync())
        {
            var fields=new string[reader.FieldCount];
            for(int i=0;i<fields.Length;i++)
            {
                if(reader.IsDBNull(i))fields[i]="N";
                else if(reader.GetValue(i) is byte[] bytes)fields[i]="B"+Convert.ToHexString(bytes);
                else fields[i]="S"+Convert.ToString(reader.GetValue(i),CultureInfo.InvariantCulture);
            }
            output.Add(fields);
        }
        return output.ToArray();
    }
    private static string Digest(IEnumerable<string[]> rows)
    {
        var canonical=rows.Select(r=>string.Join("|",r.Select(s=>Convert.ToBase64String(Encoding.UTF8.GetBytes(s)))))
            .OrderBy(v=>v,StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",canonical))));
    }
    private static string ReadPinned(string path,string expected)
    {
        var file=new FileInfo(Path.GetFullPath(path));
        if(!file.Exists||(file.Attributes&FileAttributes.ReparsePoint)!=0||
           file.Directory is null||(file.Directory.Attributes&FileAttributes.ReparsePoint)!=0)
            throw new InvalidOperationException("Fixture pin path refused.");
        var bytes=File.ReadAllBytes(file.FullName);
        if(Convert.ToHexString(SHA256.HashData(bytes))!=expected)
            throw new InvalidOperationException("Fixture pin hash drift.");
        return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
    }
    internal static string ExtractPinnedMetadata()
    {
        _=ReadPinned(Path.Combine("src","RAC.Infrastructure","RacSqlRuntimePermissionProbe.cs"),ProbeSha);
        var module=ReadPinned(Path.Combine("tools","RacForwardBackupCopy62Sql.psm1"),ModuleSha);
        var found=Regex.Matches(module,"""(?ms)^ \$extraAcl=@"\r?\n(?<sql>.*?)\r?\n"@\r?$""");
        if(found.Count!=1)throw new InvalidOperationException("Fixture metadata block anchor drift.");
        var sql=found[0].Groups["sql"].Value;
        // Existing audited block only. No interpolation or batch/command escape.
        if(sql.Contains('$')||Regex.IsMatch(sql,@"(?im)^\s*(?:GO\b|:|!!)")||
           !sql.Contains("THROW 51124",StringComparison.Ordinal)||!sql.Contains("THROW 51121",StringComparison.Ordinal))
            throw new InvalidOperationException("Fixture metadata block refused.");
        return sql;
    }
    private static async Task AssertLocal(SqlConnection c,string expected)
    {
        if(c.DataSource!=GuidTransportIdentity.LocalInstance||c.Database!=expected||
           !(await Scalar(c,"SELECT DB_NAME();") is string actual)||actual!=expected||
           await Int(c,"SELECT CONVERT(int,SERVERPROPERTY('IsLocalDB'));")!=1)
            throw new InvalidOperationException("LocalDB fixture guard failed.");
    }
    private static async Task<GuidTransportIdentity> Identity(SqlConnection c,string db,string run)
    {
        await AssertLocal(c,db);
        var id=new GuidTransportIdentity(run,db,c.DataSource,await Int(c,"SELECT DB_ID();"),await Int(c,"SELECT @@SPID;"),
            await Scalar(c,$"SELECT CONVERT(nvarchar(64),value) FROM sys.extended_properties WHERE class=0 AND name=N'{Marker}';") as string??"");
        id.AssertValid();return id;
    }
    private static async Task AssertSame(SqlConnection c,GuidTransportIdentity expected)
    {
        if(await Identity(c,expected.Database,expected.Run)!=expected)
            throw new InvalidOperationException("Fixture session or owner changed.");
    }
    private static async Task<Dictionary<string,long>> Counts(SqlConnection c)
    {
        var tables=await Rows(c,"SELECT s.name,t.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE t.is_ms_shipped=0 AND NOT(s.name=N'dbo' AND t.name=N'__EFMigrationsHistory');");
        var result=new Dictionary<string,long>(StringComparer.Ordinal);
        foreach(var table in tables)
        {
            if(table.Length!=2||!table[0].StartsWith('S')||!table[1].StartsWith('S'))throw new InvalidOperationException("Fixture table metadata invalid.");
            var schema=table[0][1..];var name=table[1][1..];var key=schema+"."+name;
            var count=Convert.ToInt64(await Scalar(c,$"SELECT COUNT_BIG(*) FROM {Quote(schema)}.{Quote(name)};"),CultureInfo.InvariantCulture);
            result.Add(key,count);
        }
        return result;
    }
    private static async Task<string[]> History(SqlConnection c)
    {
        var values=await Rows(c,"SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;");
        return values.Select(x=>x.Length==1&&x[0].StartsWith('S')?x[0][1..]:throw new InvalidOperationException("History metadata invalid.")).ToArray();
    }
    private static async Task<string> Acl(SqlConnection c,bool external)
    {
        // Logical object/column names, not transient object_id values (rollback/reapply may allocate new IDs).
        var sql="""
            SELECT p.class_desc,
                CASE p.class WHEN 1 THEN CONCAT(OBJECT_SCHEMA_NAME(p.major_id),N'.',OBJECT_NAME(p.major_id))
                  WHEN 3 THEN SCHEMA_NAME(p.major_id) WHEN 4 THEN USER_NAME(p.major_id)
                  ELSE CONVERT(nvarchar(30),p.major_id) END,
                CASE WHEN p.class=1 AND p.minor_id>0 THEN COL_NAME(p.major_id,p.minor_id) ELSE CONVERT(nvarchar(30),p.minor_id) END,
                USER_NAME(p.grantee_principal_id),USER_NAME(p.grantor_principal_id),p.type,p.state
            FROM sys.database_permissions p
            """;
        if(external)sql+=" WHERE p.grantee_principal_id<>DATABASE_PRINCIPAL_ID('rac_runtime')";
        return Digest(await Rows(c,sql+";"));
    }
    private static async Task<string> Membership(SqlConnection c)=>Digest(await Rows(c,"SELECT USER_NAME(role_principal_id),USER_NAME(member_principal_id) FROM sys.database_role_members;"));
    private static async Task<string> Schema(SqlConnection c)
    {
        var rows=new List<string[]>();
        async Task Add(string kind,string sql){rows.AddRange((await Rows(c,sql)).Select(r=>new[]{kind}.Concat(r).ToArray()));}
        await Add("schema","SELECT name,USER_NAME(principal_id) FROM sys.schemas;");
        await Add("table","SELECT SCHEMA_NAME(schema_id),name FROM sys.tables WHERE is_ms_shipped=0;");
        await Add("column","""
            SELECT OBJECT_SCHEMA_NAME(t.object_id),t.name,c.name,c.column_id,c.system_type_id,c.max_length,c.precision,c.scale,c.is_nullable,c.is_identity,c.is_computed,c.collation_name,
                dc.definition,cc.definition,cc.is_persisted
            FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id
            LEFT JOIN sys.default_constraints dc ON dc.object_id=c.default_object_id
            LEFT JOIN sys.computed_columns cc ON cc.object_id=c.object_id AND cc.column_id=c.column_id
            WHERE t.is_ms_shipped=0;
            """);
        await Add("index","""
            SELECT OBJECT_SCHEMA_NAME(t.object_id),t.name,CASE WHEN k.is_system_named=1 THEN N'' ELSE i.name END,
                i.type,i.is_unique,i.is_primary_key,i.is_unique_constraint,i.is_disabled,i.has_filter,i.filter_definition,
                ic.key_ordinal,ic.index_column_id,ic.is_descending_key,ic.is_included_column,COL_NAME(ic.object_id,ic.column_id)
            FROM sys.tables t JOIN sys.indexes i ON i.object_id=t.object_id
            LEFT JOIN sys.key_constraints k ON k.parent_object_id=i.object_id AND k.unique_index_id=i.index_id
            LEFT JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
            WHERE t.is_ms_shipped=0;
            """);
        await Add("fk","""
            SELECT OBJECT_SCHEMA_NAME(f.parent_object_id),OBJECT_NAME(f.parent_object_id),CASE WHEN f.is_system_named=1 THEN N'' ELSE f.name END,
                OBJECT_SCHEMA_NAME(f.referenced_object_id),OBJECT_NAME(f.referenced_object_id),
                f.is_disabled,f.is_not_trusted,f.delete_referential_action,f.update_referential_action,
                fc.constraint_column_id,COL_NAME(fc.parent_object_id,fc.parent_column_id),COL_NAME(fc.referenced_object_id,fc.referenced_column_id)
            FROM sys.foreign_keys f JOIN sys.foreign_key_columns fc ON fc.constraint_object_id=f.object_id;
            """);
        await Add("check","SELECT OBJECT_SCHEMA_NAME(parent_object_id),OBJECT_NAME(parent_object_id),CASE WHEN is_system_named=1 THEN N'' ELSE name END,definition,is_disabled,is_not_trusted FROM sys.check_constraints;");
        await Add("trigger","SELECT OBJECT_SCHEMA_NAME(parent_id),OBJECT_NAME(parent_id),name,is_disabled,is_instead_of_trigger,OBJECT_DEFINITION(object_id) FROM sys.triggers WHERE is_ms_shipped=0 AND parent_class=1;");
        return Digest(rows);
    }
    private static async Task<bool> RuntimeProfile(SqlConnection c)
    {
        await Exec(c,"EXECUTE AS USER=N'rac_api_runtime';");
        try
        {
            try{await RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(c,default);return true;}
            catch(InvalidOperationException){return false;}
        }
        finally{await Exec(c,"REVERT;");}
    }
    // Transaction-owned application locks may only be observed in an active user transaction (SQL3918).
    // Idle phases must be demonstrably idle; forward phases must hold the exact exclusive lock.
    internal static async Task<bool> ObserveTransactionLock(string phase,int count,int state,Func<Task<string?>> query)
    {
        if(phase is "BASELINE" or "AFTER_ROLLBACK" or "AFTER_COMMIT")
        {
            if(count!=0||state!=0)throw new InvalidOperationException("GUID idle phase contains a transaction.");
            return false;
        }
        if(phase is not ("BEFORE_ROLLBACK" or "BEFORE_COMMIT")||count!=1||state!=1)
            throw new InvalidOperationException("GUID transaction phase invalid.");
        if(await query()!="Exclusive")throw new InvalidOperationException("GUID exclusive application lock missing.");
        return true;
    }
    private static async Task<GuidTransportCheckpoint> Capture(SqlConnection c,GuidTransportIdentity id,
        string phase,IReadOnlyCollection<string> originalNames,int verifiedBatches,string metadata)
    {
        await AssertSame(c,id);
        var rows=await Counts(c);
        if(originalNames.Any(x=>!rows.ContainsKey(x)))throw new InvalidOperationException("Original synthetic table missing.");
        var extras=rows.Keys.Except(originalNames,StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        var isForward=phase is "BEFORE_ROLLBACK" or "BEFORE_COMMIT" or "AFTER_COMMIT";
        if(isForward?!extras.SetEquals(ExpectedNewObjects):extras.Count!=0)throw new InvalidOperationException("GUID fixture object inventory drift.");
        var history=await History(c);
        var runtime=await RuntimeProfile(c);
        // Executes exact pinned read-only metadata + effective ACL predicates; no independent boolean supplied.
        // That block explicitly REVERTs impersonation on success/failure and throws on any failed metadata/ACL.
        var metadataPassed=false;
        if(isForward){await Exec(c,metadata);metadataPassed=true;}
        await AssertSame(c,id);
        var transactionCount=await Int(c,"SELECT @@TRANCOUNT;");
        var transactionState=await Int(c,"SELECT XACT_STATE();");
        var exclusiveLock=await ObserveTransactionLock(phase,transactionCount,transactionState,
            async () => (await Scalar(c,$"SELECT APPLOCK_MODE('public',N'RAC_GUID_TRANSPORT62_{id.Run}','Transaction');")) as string);
        return new(phase,id,transactionCount,transactionState,history.Length,
            ForwardPlan.HashIds(history),await Int(c,"SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0;"),
            Digest(originalNames.Select(x=>new[]{x,rows[x].ToString(CultureInfo.InvariantCulture)})),
            await Acl(c,false),await Acl(c,true),await Membership(c),await Schema(c),
            extras.Count,extras.Sum(x=>rows[x]),verifiedBatches,runtime,metadataPassed,metadataPassed,metadataPassed,
            exclusiveLock);
    }
    private static void Print(GuidTransportCheckpoint r)=>Console.WriteLine(
        $"GUID_RECEIPT phase={r.Phase} run={r.Identity.Run} databaseId={r.Identity.DatabaseId} session={r.Identity.SessionId} history={r.HistoryCount} historySha={r.HistorySha} tables={r.TableCount} originalRowsSha={r.OriginalRowsSha} aclSha={r.AclSha} externalAclSha={r.ExternalAclSha} membershipSha={r.MembershipSha} schemaSha={r.SchemaSha} txCount={r.TransactionCount} txState={r.TransactionState} newObjects={r.NewObjectCount} newRows={r.NewRows} batches={r.VerifiedBatchCount} profile={r.RuntimeV2} metadataAcl={r.AppendOnlyMetadata} lock={r.ExclusiveLock}");
    private static async Task<GuidTransportCheckpoint> BeginAndApply(SqlConnection c,GuidTransportIdentity id,
        ForwardArtifact artifact,string phase,IReadOnlyCollection<string> originalNames,string[] baselineHistory,string metadata)
    {
        await AssertSame(c,id);
        if(await Int(c,"SELECT @@TRANCOUNT;")!=0)throw new InvalidOperationException("Unexpected preexisting transaction.");
        await Exec(c,"SET XACT_ABORT ON; BEGIN TRANSACTION;");
        try
        {
            var lockResult=await Int(c,$"""
                DECLARE @rc int;
                EXEC @rc=sys.sp_getapplock @Resource=N'RAC_GUID_TRANSPORT62_{id.Run}',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=0;
                SELECT @rc;
                """);
            if(lockResult<0)throw new InvalidOperationException("Fixture administration lock unavailable.");
            int verified=0;
            foreach(var batch in artifact.Batches)
            {
                await AssertSame(c,id);await Exec(c,batch.Sql);await AssertSame(c,id);
                if(await Int(c,"SELECT @@TRANCOUNT;")!=1||await Int(c,"SELECT XACT_STATE();")!=1)
                    throw new InvalidOperationException("Fixture outer transaction escaped.");
                verified++;
                var expected=baselineHistory.Concat(artifact.Batches.Take(verified).Select(x=>x.Id));
                if(!(await History(c)).SequenceEqual(expected,StringComparer.Ordinal))
                    throw new InvalidOperationException("Fixture per-batch history mismatch.");
            }
            await Exec(c,artifact.RoleSql);await AssertSame(c,id);
            return await Capture(c,id,phase,originalNames,verified,metadata);
        }
        catch{await Exec(c,"IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;");throw;}
    }
    internal static async Task<int> Run()
    {
        if(!OperatingSystem.IsWindows()||Environment.MachineName!="DESKTOP-MI73RHO")
            throw new InvalidOperationException("GUID synthetic fixture host refused.");
        var cwd=new DirectoryInfo(Environment.CurrentDirectory);
        if(cwd.Name!="Stage02-OperationalReceiptGuard"||(cwd.Attributes&FileAttributes.ReparsePoint)!=0)
            throw new InvalidOperationException("Expected detached GUID transport fixture checkout.");
        var artifact=ForwardPlan.Create(62);
        var metadata=ExtractPinnedMetadata();
        var run=Guid.NewGuid().ToString("N");var db=GuidTransportIdentity.Prefix+run;
        var created=false;var marked=false;var success=false;var cleanup=false;var databaseId=0;string phase="PRECHECK";
        await using var master=new SqlConnection(ConnectionString("master"));
        await using var c=new SqlConnection(ConnectionString(db));
        try
        {
            await master.OpenAsync();await AssertLocal(master,"master");
            if(await Scalar(master,$"SELECT DB_ID(N'{db}');") is not DBNull)throw new InvalidOperationException("GUID fixture collision.");
            phase="CREATE_GUID";await Exec(master,$"CREATE DATABASE [{db}];");created=true;
            databaseId=await Int(master,$"SELECT DB_ID(N'{db}');");
            if(databaseId<=4)throw new InvalidOperationException("GUID fixture id invalid.");
            await c.OpenAsync();await AssertLocal(c,db);
            if(await Int(c,"SELECT DB_ID();")!=databaseId||await Int(c,"SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0;")!=0)
                throw new InvalidOperationException("Fresh fixture database expected.");
            await Exec(c,$"EXEC sys.sp_addextendedproperty @name=N'{Marker}',@value=N'{run}';");marked=true;
            var id=await Identity(c,db,run);
            phase="MIGRATE_SYNTHETIC_BASELINE";
            await using(var context=new RacDbContext(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(ConnectionString(db)).Options))
                await context.GetService<IMigrator>().MigrateAsync(ForwardPlan.Baseline);
            await AssertSame(c,id);
            phase="SYNTHETIC_LEGACY_ROLE";
            await Exec(c,"""
                CREATE ROLE rac_runtime AUTHORIZATION dbo;
                GRANT SELECT,INSERT,UPDATE,DELETE ON SCHEMA::rac TO rac_runtime;
                GRANT SELECT ON OBJECT::dbo.__EFMigrationsHistory TO rac_runtime;
                DENY INSERT,UPDATE,DELETE ON OBJECT::dbo.__EFMigrationsHistory TO rac_runtime;
                DENY UPDATE,DELETE ON OBJECT::rac.AgentMessages TO rac_runtime;
                CREATE USER rac_api_runtime WITHOUT LOGIN;
                ALTER ROLE rac_runtime ADD MEMBER rac_api_runtime;
                """);
            phase="BASELINE_CAPTURE";
            var original=(await Counts(c)).Keys.ToArray();var baseHistory=await History(c);
            if(baseHistory.Length!=49||ForwardPlan.HashIds(baseHistory)!=ForwardPlan.BaselineDigest)
                throw new InvalidOperationException("GUID baseline digest mismatch.");
            var baseline=await Capture(c,id,"BASELINE",original,0,metadata);
            GuidTransportReceipt.AssertCheckpoint(baseline,baseline,"BASELINE");Print(baseline);
            phase="ROLLBACK_REHEARSAL";
            var beforeRollback=await BeginAndApply(c,id,artifact,"BEFORE_ROLLBACK",original,baseHistory,metadata);
            GuidTransportReceipt.AssertCheckpoint(baseline,beforeRollback,"BEFORE_ROLLBACK");Print(beforeRollback);
            await Exec(c,"ROLLBACK TRANSACTION;");
            var afterRollback=await Capture(c,id,"AFTER_ROLLBACK",original,0,metadata);
            GuidTransportReceipt.AssertCheckpoint(baseline,afterRollback,"AFTER_ROLLBACK");Print(afterRollback);
            phase="REAPPLY_PRECOMMIT";
            var beforeCommit=await BeginAndApply(c,id,artifact,"BEFORE_COMMIT",original,baseHistory,metadata);
            GuidTransportReceipt.AssertCheckpoint(baseline,beforeCommit,"BEFORE_COMMIT");
            if(beforeCommit.AclSha!=beforeRollback.AclSha||beforeCommit.SchemaSha!=beforeRollback.SchemaSha)
                throw new InvalidOperationException("Fixture reapply receipt changed.");
            Print(beforeCommit);
            phase="COMMIT_DISPOSABLE_GUID_ONLY";
            await AssertSame(c,id);
            await Exec(c,"COMMIT TRANSACTION;");
            var afterCommit=await Capture(c,id,"AFTER_COMMIT",original,beforeCommit.VerifiedBatchCount,metadata);
            new GuidTransportReceipt(baseline,beforeRollback,afterRollback,beforeCommit,afterCommit).AssertValid();Print(afterCommit);
            phase="DBCC";await Exec(c,"DBCC CHECKDB WITH NO_INFOMSGS;");
            success=true;
        }
        catch(SqlException ex){foreach(SqlError error in ex.Errors)Console.WriteLine($"GUID_TRANSPORT_SQL_FAILED phase={phase} number={error.Number} line={error.LineNumber}");}
        catch(Exception ex){Console.WriteLine($"GUID_TRANSPORT_FAILED phase={phase} type={ex.GetType().Name}");}
        finally
        {
            if(!created)cleanup=true;
            else
            {
                try
                {
                    if(!marked)throw new InvalidOperationException("Fixture ownership marker was not established.");
                    if(c.State!=ConnectionState.Open)await c.OpenAsync();
                    await AssertLocal(c,db);
                    if(await Int(c,"SELECT DB_ID();")!=databaseId||
                        await Scalar(c,$"SELECT CONVERT(nvarchar(64),value) FROM sys.extended_properties WHERE class=0 AND name=N'{Marker}';") as string!=run)
                        throw new InvalidOperationException("Fixture cleanup ownership mismatch.");
                    await Exec(c,"IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;");
                    await c.CloseAsync();
                    await AssertLocal(master,"master");
                    if(await Int(master,$"SELECT DB_ID(N'{db}');")!=databaseId)
                        throw new InvalidOperationException("Fixture cleanup database id drift.");
                    await Exec(master,$"DROP DATABASE [{db}];");
                    cleanup=await Scalar(master,$"SELECT DB_ID(N'{db}');") is DBNull;
                }
                catch{Console.WriteLine($"GUID_TRANSPORT_CLEANUP_BLOCKED run={run}");}
            }
            Console.WriteLine($"GUID_TRANSPORT_END run={run} success={success} cleanup={cleanup} SyntheticLocalDbOnly=true");
        }
        return success&&cleanup?0:3;
    }
}
