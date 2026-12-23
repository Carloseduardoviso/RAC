using System.Data;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Data.SqlClient;
using RAC.Infrastructure;

[SupportedOSPlatform("windows")]
internal static class PrivateBackupCopyFixture
{
    private static SqlConnection Connect(PrivateBackupIdentity identity,string database)
    {
        if(database!="master"&&database!=identity.Database)throw new InvalidOperationException("Private database selector rejected.");
        return new(new SqlConnectionStringBuilder
        {
            DataSource=@"(localdb)\"+identity.Instance,InitialCatalog=database,IntegratedSecurity=true,
            Pooling=false,Encrypt=SqlConnectionEncryptOption.Mandatory,TrustServerCertificate=true,
            ConnectTimeout=15,ApplicationName="RAC-PrivateBackupCopy58"
        }.ConnectionString);
    }
    private static string Quote(string identifier)=>"["+identifier.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string Literal(string value)=>"N'"+value.Replace("'","''",StringComparison.Ordinal)+"'";
    private static bool Under(string parent,string path)=>Path.GetFullPath(path).StartsWith(
        Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);

    private static void AssertAcl(FileSystemInfo entry,bool root=false)
    {
        if(!entry.Exists||(entry.Attributes&FileAttributes.ReparsePoint)!=0)
            throw new InvalidOperationException("Private entry identity mismatch.");
        using var identity=WindowsIdentity.GetCurrent();
        var current=identity.User??throw new InvalidOperationException("Windows identity unavailable.");
        var allowed=new HashSet<string>(StringComparer.Ordinal){current.Value,"S-1-5-18","S-1-5-32-544"};
        FileSystemSecurity acl=entry switch
        {
            DirectoryInfo d=>d.GetAccessControl(AccessControlSections.Access|AccessControlSections.Owner),
            FileInfo f=>f.GetAccessControl(AccessControlSections.Access|AccessControlSections.Owner),
            _=>throw new InvalidOperationException("Unsupported private entry.")
        };
        if(acl.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner||
            !allowed.Contains(owner.Value)||(root&&(owner.Value!=current.Value||!acl.AreAccessRulesProtected)))
            throw new InvalidOperationException("Private ACL owner mismatch.");
        var rules=acl.GetAccessRules(true,true,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray();
        if(rules.Length==0||rules.Any(r=>!allowed.Contains(r.IdentityReference.Value)||r.AccessControlType!=AccessControlType.Allow))
            throw new InvalidOperationException("Private ACL broad access.");
    }
    private static void AssertPrivateTree(string path)
    {
        var directory=new DirectoryInfo(path);
        AssertAcl(directory,true);
        var queue=new Queue<DirectoryInfo>();
        queue.Enqueue(directory);
        var count=0;
        while(queue.TryDequeue(out var dir))
        {
            foreach(var entry in dir.EnumerateFileSystemInfos())
            {
                if(++count>128)throw new InvalidOperationException("Private inventory limit.");
                AssertAcl(entry);
                if(entry is DirectoryInfo child)queue.Enqueue(child);
            }
        }
    }
    private static void AssertMarker(PrivateBackupIdentity identity)
    {
        AssertPrivateTree(identity.Directory);
        var marker=new FileInfo(Path.Combine(identity.Directory,"owner.marker"));
        AssertAcl(marker);
        if(marker.Length!=32||File.ReadAllText(marker.FullName)!=identity.Run)
            throw new InvalidOperationException("Private run marker mismatch.");
    }
    private static void VerifyPlain(PrivateBackupIdentity identity)
    {
        AssertMarker(identity);
        var backup=new FileInfo(identity.PlainBackup);
        var digest=new FileInfo(identity.PlainDigest);
        AssertAcl(backup);AssertAcl(digest);
        if(backup.Length is <=0 or >55730240||digest.Length!=64)
            throw new InvalidOperationException("Private backup size mismatch.");
        using var input=File.OpenRead(backup.FullName);
        if(Convert.ToHexString(SHA256.HashData(input))!=File.ReadAllText(digest.FullName))
            throw new InvalidOperationException("Private backup digest mismatch.");
        if(File.Exists(identity.DataFile)||File.Exists(identity.LogFile))
            throw new InvalidOperationException("Private restore file collision.");
    }
    private static async Task VerifyInstance(SqlConnection master,PrivateBackupIdentity identity,bool allowTarget)
    {
        AssertPrivateTree(identity.InstanceDirectory);
        var flag=await UpgradeFixture.Scalar(master,"""
            SELECT CASE WHEN DB_NAME()=N'master' AND CONVERT(int,SERVERPROPERTY('IsLocalDB'))=1
              AND CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=17
              AND CONVERT(int,SERVERPROPERTY('EngineEdition'))=4
              AND DB_ID(N'RAC_Isolated') IS NULL THEN 1 ELSE 0 END;
            """);
        if(Convert.ToInt32(flag)!=1)throw new InvalidOperationException("Private LocalDB17 identity mismatch.");
        await using(var cmd=new SqlCommand("SELECT name FROM sys.databases WHERE database_id>4;",master))
        await using(var reader=await cmd.ExecuteReaderAsync())
        {
            var count=0;
            while(await reader.ReadAsync())
            {
                if(++count>1||!allowTarget||reader.GetString(0)!=identity.Database)
                    throw new InvalidOperationException("Private instance has unexpected database.");
            }
        }
        await using(var cmd=new SqlCommand("SELECT physical_name FROM sys.master_files WHERE database_id BETWEEN 1 AND 4;",master))
        await using(var reader=await cmd.ExecuteReaderAsync())
        {
            var count=0;
            while(await reader.ReadAsync())
            {
                if(++count>20||!Under(identity.InstanceDirectory,reader.GetString(0)))
                    throw new InvalidOperationException("System database path outside private instance.");
                AssertAcl(new FileInfo(reader.GetString(0)));
            }
            if(count<4)throw new InvalidOperationException("System file inventory incomplete.");
        }
    }
    private static SqlCommand BackupCommand(SqlConnection connection,string sql,PrivateBackupIdentity identity)
    {
        var cmd=new SqlCommand(sql,connection){CommandTimeout=180};
        cmd.Parameters.Add("@path",SqlDbType.NVarChar,4000).Value=identity.PlainBackup;
        return cmd;
    }
    private static async Task VerifyBackupMetadata(SqlConnection master,PrivateBackupIdentity identity)
    {
        await using(var cmd=BackupCommand(master,"RESTORE HEADERONLY FROM DISK=@path;",identity))
        await using(var reader=await cmd.ExecuteReaderAsync())
        {
            if(!await reader.ReadAsync())throw new InvalidOperationException("Backup header missing.");
            var header=new CopyBackupHeader(
                reader.GetString(reader.GetOrdinal("DatabaseName")),
                Convert.ToInt32(reader["BackupType"]),Convert.ToInt32(reader["SoftwareVersionMajor"]),
                Convert.ToBoolean(reader["HasBackupChecksums"]),Convert.ToBoolean(reader["IsCopyOnly"]),
                Convert.ToInt64(reader["BackupSize"]),Convert.ToInt64(reader["CompressedBackupSize"]),
                reader["EncryptorThumbprint"] is not DBNull||reader["EncryptorType"] is not DBNull);
            PrivateBackupMetadata.VerifyHeader(header);
            if(await reader.ReadAsync())throw new InvalidOperationException("Extra backup set.");
        }
        await using(var cmd=BackupCommand(master,"RESTORE FILELISTONLY FROM DISK=@path;",identity))
        await using(var reader=await cmd.ExecuteReaderAsync())
        {
            var files=new List<CopyBackupFile>();
            while(await reader.ReadAsync())
            {
                if(files.Count==2)throw new InvalidOperationException("Extra backup file.");
                files.Add(new(reader.GetString(reader.GetOrdinal("LogicalName")),reader.GetString(reader.GetOrdinal("Type")).Trim(),
                    Convert.ToInt64(reader["Size"]),Convert.ToBoolean(reader["IsPresent"]),reader["TDEThumbprint"] is not DBNull));
            }
            PrivateBackupMetadata.VerifyFiles(files);
        }
        await using(var cmd=BackupCommand(master,"RESTORE VERIFYONLY FROM DISK=@path WITH CHECKSUM;",identity))
            await cmd.ExecuteNonQueryAsync();
    }
    private static async Task Restore(SqlConnection master,PrivateBackupIdentity identity)
    {
        var sql=$"RESTORE DATABASE {Quote(identity.Database)} FROM DISK=@path WITH CHECKSUM, "+
            $"MOVE N'RAC_Isolated' TO {Literal(identity.DataFile)}, MOVE N'RAC_Isolated_log' TO {Literal(identity.LogFile)};";
        await using var cmd=BackupCommand(master,sql,identity);
        await cmd.ExecuteNonQueryAsync();
    }
    private static async Task VerifyRestoredFlags(SqlConnection master,PrivateBackupIdentity identity,int databaseId)
    {
        if(databaseId<=4)throw new InvalidOperationException("Restored database identity invalid.");
        await using var cmd=new SqlCommand("""
            SELECT state_desc,is_trustworthy_on,is_db_chaining_on,is_broker_enabled
            FROM sys.databases WHERE name=@database AND database_id=@id;
            """,master);
        cmd.Parameters.Add("@database",SqlDbType.NVarChar,128).Value=identity.Database;
        cmd.Parameters.Add("@id",SqlDbType.Int).Value=databaseId;
        await using var reader=await cmd.ExecuteReaderAsync();
        if(!await reader.ReadAsync())throw new InvalidOperationException("Restored database flags missing.");
        PrivateBackupMetadata.VerifyDatabaseFlags(reader.GetString(0),reader.GetBoolean(1),reader.GetBoolean(2),reader.GetBoolean(3));
        if(await reader.ReadAsync())throw new InvalidOperationException("Restored database flags ambiguous.");
    }
    private static async Task AssertTarget(SqlConnection connection,PrivateBackupIdentity identity,int databaseId,bool marker)
    {
        if(databaseId<=4||(await UpgradeFixture.Scalar(connection,"SELECT DB_NAME();") as string)!=identity.Database||
            Convert.ToInt32(await UpgradeFixture.Scalar(connection,"SELECT DB_ID();"))!=databaseId)
            throw new InvalidOperationException("Restored GUID DB identity mismatch.");
        var run=await UpgradeFixture.Scalar(connection,"SELECT CONVERT(nvarchar(64),value) FROM sys.extended_properties WHERE class=0 AND name=N'RacForwardCopyOwner';") as string;
        if(marker?run!=identity.Run:run is not null)throw new InvalidOperationException("Restored GUID marker mismatch.");
        await using var cmd=new SqlCommand("SELECT name,physical_name FROM sys.database_files;",connection);
        await using var reader=await cmd.ExecuteReaderAsync();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        while(await reader.ReadAsync())
        {
            var expected=reader.GetString(0) switch
            {
                "RAC_Isolated"=>identity.DataFile,
                "RAC_Isolated_log"=>identity.LogFile,
                _=>throw new InvalidOperationException("Unexpected restored logical file.")
            };
            if(!seen.Add(expected)||!string.Equals(Path.GetFullPath(reader.GetString(1)),expected,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Restored physical path mismatch.");
            AssertAcl(new FileInfo(expected));
        }
        if(seen.Count!=2)throw new InvalidOperationException("Restored file count mismatch.");
    }
    private static async Task<string> AclSnapshot(SqlConnection connection)
    {
        var rows=new List<string>();
        await using var cmd=new SqlCommand("""
            SELECT CONCAT('P:',class,':',major_id,':',minor_id,':',grantee_principal_id,':',grantor_principal_id,':',type,':',state)
            FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state;
            SELECT CONCAT('R:',role_principal_id,':',member_principal_id)
            FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id;
            """,connection);
        await using var reader=await cmd.ExecuteReaderAsync();
        do
        {
            while(await reader.ReadAsync())
            {
                if(rows.Count>=10000)throw new InvalidOperationException("ACL metadata cap.");
                rows.Add(reader.GetString(0));
            }
        }while(await reader.NextResultAsync());
        return ForwardPlan.HashIds(rows);
    }
    private static async Task<Dictionary<string,long>> RowCounts(SqlConnection connection)
    {
        var names=new List<(string Schema,string Name)>();
        await using(var cmd=new SqlCommand("""
            SELECT s.name,t.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
            WHERE t.is_ms_shipped=0 AND NOT(s.name=N'dbo' AND t.name=N'__EFMigrationsHistory');
            """,connection))
        await using(var reader=await cmd.ExecuteReaderAsync())
        {
            while(await reader.ReadAsync())
            {
                if(names.Count>=80)throw new InvalidOperationException("Table metadata cap.");
                names.Add((reader.GetString(0),reader.GetString(1)));
            }
        }
        var result=new Dictionary<string,long>(StringComparer.Ordinal);
        foreach(var (schema,name) in names)
        {
            await using var count=new SqlCommand("SELECT COUNT_BIG(*) FROM "+Quote(schema)+"."+Quote(name)+";",connection){CommandTimeout=30};
            result.Add(schema+"\0"+name,Convert.ToInt64(await count.ExecuteScalarAsync()));
        }
        return result;
    }
    private static async Task AssertTableCount(SqlConnection connection,int count)
    {
        if(Convert.ToInt32(await UpgradeFixture.Scalar(connection,"SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0;"))!=count)
            throw new InvalidOperationException("Restored table count mismatch.");
    }
    private static async Task AssertCopiedUser(SqlConnection connection)
    {
        var result=await UpgradeFixture.Scalar(connection,"""
            SELECT CASE WHEN EXISTS(SELECT 1 FROM sys.database_role_members m
             JOIN sys.database_principals u ON u.principal_id=m.member_principal_id
             JOIN sys.database_principals r ON r.principal_id=m.role_principal_id
             WHERE u.name=N'rac_api_runtime' AND u.type IN ('S','U') AND r.name=N'rac_runtime')
             THEN 1 ELSE 0 END;
            """);
        if(Convert.ToInt32(result)!=1)throw new InvalidOperationException("Copied runtime principal absent.");
    }

    internal static async Task<int> ProbePrivateInstance(PrivateBackupIdentity identity)
    {
        try
        {
            await using var master=Connect(identity,"master");
            await master.OpenAsync();
            await VerifyInstance(master,identity,false);
            Console.WriteLine("PRIVATE_COPY_INSTANCE_PREFLIGHT_OK");
            return 0;
        }
        catch(SqlException ex)
        {
            foreach(SqlError error in ex.Errors)Console.WriteLine($"PRIVATE_COPY_INSTANCE_SQL_ERROR number={error.Number}");
        }
        catch(Exception ex){Console.WriteLine($"PRIVATE_COPY_INSTANCE_FAILED type={ex.GetType().Name}");}
        return 3;
    }

    internal static async Task<int> Run(PrivateBackupIdentity identity,ForwardArtifact artifact)
    {
        ForwardPlan.VerifySqlDigest(artifact.Sql,58);
        if(artifact.Batches.Count!=9)return 2;
        var stage="PRIVATE_PATHS";var created=false;var marked=false;var success=false;var cleanup=false;var databaseId=0;
        await using var master=Connect(identity,"master");
        await using var connection=Connect(identity,identity.Database);
        async Task Rollback()=>await UpgradeFixture.Execute(connection,"IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;");
        try
        {
            VerifyPlain(identity);
            stage="LOCALDB_IDENTITY";
            await master.OpenAsync();
            await VerifyInstance(master,identity,false);
            stage="HEADER_FILELIST_VERIFY";
            await VerifyBackupMetadata(master,identity);
            Console.WriteLine("PRIVATE_COPY_HEADER_FILELIST_CHECKSUM_OK");
            stage="RESTORE_PRIVATE_GUID";
            await Restore(master,identity);
            created=true;
            databaseId=Convert.ToInt32(await UpgradeFixture.Scalar(master,$"SELECT DB_ID({Literal(identity.Database)});"));
            // Reject inherited activation/trust settings before any target DB session.
            stage="RESTORED_DB_FLAGS";
            await VerifyRestoredFlags(master,identity,databaseId);
            await connection.OpenAsync();
            await AssertTarget(connection,identity,databaseId,false);
            await UpgradeFixture.Execute(connection,$"EXEC sys.sp_addextendedproperty @name=N'RacForwardCopyOwner',@value={Literal(identity.Run)};");
            marked=true;
            await AssertTarget(connection,identity,databaseId,true);
            // No further plaintext backup reads; SQL has its own private restored MDF/LDF.
            File.Delete(identity.PlainBackup);
            if(File.Exists(identity.PlainBackup))throw new InvalidOperationException("Plain backup cleanup failed.");
            stage="BASELINE_DBCC";
            await UpgradeFixture.Execute(connection,$"DBCC CHECKDB ({Quote(identity.Database)}) WITH NO_INFOMSGS, ALL_ERRORMSGS;");
            await UpgradeFixture.AssertHistory(connection,49,ForwardPlan.BaselineDigest);
            await UpgradeFixture.AssertNewObjects(connection,false,58);
            await AssertTableCount(connection,65);
            await AssertCopiedUser(connection);
            var baseline=await RowCounts(connection);
            var baselineAcl=await AclSnapshot(connection);
            var rejected=false;
            await UpgradeFixture.AsRuntime(connection,async()=>
            {
                try{await RacSqlRuntimePermissionProbe.ValidateOpenConnectionAsync(connection,default);}
                catch(InvalidOperationException){rejected=true;}
            },copiedRuntime:true);
            if(!rejected)throw new InvalidOperationException("Partial copied profile unexpectedly accepted.");
            Console.WriteLine("PRIVATE_COPY_BASELINE_49_DBCC_PROFILE_REJECTED_OK");

            async Task Apply(bool rollback)
            {
                await AssertTarget(connection,identity,databaseId,true);
                await UpgradeFixture.AssertHistory(connection,49,ForwardPlan.BaselineDigest);
                await UpgradeFixture.Execute(connection,"BEGIN TRANSACTION;");
                try
                {
                    foreach(var batch in artifact.Batches)
                    {
                        stage="FORWARD_"+batch.Id;
                        await UpgradeFixture.Execute(connection,batch.Sql);
                        if(Convert.ToInt32(await UpgradeFixture.Scalar(connection,"SELECT @@TRANCOUNT;"))!=1||
                           Convert.ToInt32(await UpgradeFixture.Scalar(connection,"SELECT XACT_STATE();"))!=1)
                            throw new InvalidOperationException("Outer copy transaction escaped.");
                    }
                    stage="COPIED_ROLE_V2";
                    await UpgradeFixture.Execute(connection,artifact.RoleSql);
                    if(Convert.ToInt32(await UpgradeFixture.Scalar(connection,"SELECT @@TRANCOUNT;"))!=1||
                       Convert.ToInt32(await UpgradeFixture.Scalar(connection,"SELECT XACT_STATE();"))!=1)
                        throw new InvalidOperationException("Copied role transaction escaped.");
                    await UpgradeFixture.AssertHistory(connection,58,ForwardPlan.CompleteDigest);
                    await UpgradeFixture.AssertNewObjects(connection,true,58);
                    await AssertTableCount(connection,77);
                    await UpgradeFixture.VerifyNewRuntime(connection,58,copiedRuntime:true);
                    PrivateBackupMetadata.VerifyCounts(baseline,await RowCounts(connection),false);
                    if(rollback){stage="INTENTIONAL_COPY_ROLLBACK";await Rollback();}
                    else{stage="COMMIT_PRIVATE_COPY";await UpgradeFixture.Execute(connection,"COMMIT TRANSACTION;");}
                }
                catch{await Rollback();throw;}
            }
            await Apply(true);
            await UpgradeFixture.AssertHistory(connection,49,ForwardPlan.BaselineDigest);
            await UpgradeFixture.AssertNewObjects(connection,false,58);
            await AssertTableCount(connection,65);
            PrivateBackupMetadata.VerifyCounts(baseline,await RowCounts(connection),true);
            if(await AclSnapshot(connection)!=baselineAcl)throw new InvalidOperationException("Copied rollback ACL drift.");
            Console.WriteLine("PRIVATE_COPY_ROLLBACK_49_COUNTS_ACL_OK");
            await Apply(false);
            await AssertTarget(connection,identity,databaseId,true);
            await UpgradeFixture.AssertHistory(connection,58,ForwardPlan.CompleteDigest);
            await UpgradeFixture.AssertNewObjects(connection,true,58);
            await AssertTableCount(connection,77);
            await UpgradeFixture.VerifyNewRuntime(connection,58,copiedRuntime:true);
            PrivateBackupMetadata.VerifyCounts(baseline,await RowCounts(connection),false);
            stage="TARGET_DBCC";
            await UpgradeFixture.Execute(connection,$"DBCC CHECKDB ({Quote(identity.Database)}) WITH NO_INFOMSGS, ALL_ERRORMSGS;");
            Console.WriteLine("PRIVATE_COPY_COMMIT_58_PROFILE_COUNTS_DBCC_OK");
            success=true;
        }
        catch(SqlException ex)
        {
            foreach(SqlError error in ex.Errors)Console.WriteLine($"PRIVATE_COPY_SQL_ERROR stage={stage} number={error.Number} line={error.LineNumber}");
        }
        catch(Exception ex){Console.WriteLine($"PRIVATE_COPY_FAILED stage={stage} type={ex.GetType().Name}");}
        finally
        {
            try
            {
                if(created&&marked)
                {
                    if(connection.State!=ConnectionState.Open)await connection.OpenAsync();
                    await Rollback();
                    await AssertTarget(connection,identity,databaseId,true);
                    await connection.CloseAsync();
                    await VerifyInstance(master,identity,true);
                    if(Convert.ToInt32(await UpgradeFixture.Scalar(master,$"SELECT DB_ID({Literal(identity.Database)});"))!=databaseId)
                        throw new InvalidOperationException("Private DB cleanup ID mismatch.");
                    await UpgradeFixture.Execute(master,$"DROP DATABASE {Quote(identity.Database)};");
                    cleanup=await UpgradeFixture.Scalar(master,$"SELECT DB_ID({Literal(identity.Database)});") is DBNull;
                    await VerifyInstance(master,identity,false);
                }
                else if(master.State==ConnectionState.Open)
                    cleanup=await UpgradeFixture.Scalar(master,$"SELECT DB_ID({Literal(identity.Database)});") is DBNull;
            }
            catch{cleanup=false;}
            Console.WriteLine($"PRIVATE_COPY_DB_END run={identity.Run} success={success} cleanup={cleanup}");
        }
        return success&&cleanup?0:3;
    }
}
