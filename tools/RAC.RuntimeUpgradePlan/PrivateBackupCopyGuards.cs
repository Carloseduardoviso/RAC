using System.Data;
using Microsoft.Data.SqlClient;

internal sealed record PrivateBackupIdentity(string Run,string Instance,string Database,string Directory,string InstanceDirectory)
{
    public string PlainBackup=>Path.Combine(Directory,"copy.bak");
    public string PlainDigest=>Path.Combine(Directory,"plain.sha256");
    public string DataFile=>Path.Combine(Directory,Database+".mdf");
    public string LogFile=>Path.Combine(Directory,Database+".ldf");

    internal static PrivateBackupIdentity Create(string run)
    {
        if(!Guid.TryParseExact(run,"N",out var id)||id==Guid.Empty||id.ToString("N")!=run)
            throw new InvalidOperationException("Invalid private instance run.");
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(string.IsNullOrWhiteSpace(local)||!Path.IsPathFullyQualified(local))
            throw new InvalidOperationException("Private local data unavailable.");
        var instance="RAC_Copy58_"+run;
        return new(run,instance,"RAC_UpgradeCopy_"+run,Path.Combine(local,"RAC-Viso-PrivateLocalCopy-"+run),
            Path.Combine(local,"Microsoft","Microsoft SQL Server Local DB","Instances",instance));
    }
}
internal sealed record CopyBackupHeader(string Database,int BackupType,int SourceMajor,bool Checksums,bool CopyOnly,
    long BackupSize,long CompressedSize,bool SqlEncrypted);
internal sealed record CopyBackupFile(string LogicalName,string Type,long Size,bool Present,bool Tde);
internal static class PrivateBackupMetadata
{
    // Conservative capacity limit for this pinned backup, much smaller than LocalDB17's edition limit.
    internal const long MaxCopyBytes=4L*1024*1024*1024;
    internal static void VerifyHeader(CopyBackupHeader header)
    {
        if(header.Database!="RAC_Isolated"||header.BackupType!=1||header.SourceMajor!=16||
           !header.Checksums||!header.CopyOnly||header.SqlEncrypted||
           header.BackupSize is <=0 or >MaxCopyBytes||header.CompressedSize is <=0 or >MaxCopyBytes)
            throw new InvalidOperationException("Backup header scope incompatible.");
    }
    internal static void VerifyFiles(IReadOnlyList<CopyBackupFile> files)
    {
        if(files.Count!=2||files.Any(f=>!f.Present||f.Tde||f.Size is <=0 or >MaxCopyBytes)||
           files.Sum(f=>f.Size)>MaxCopyBytes||
           files.Count(f=>f.LogicalName=="RAC_Isolated"&&f.Type=="D")!=1||
           files.Count(f=>f.LogicalName=="RAC_Isolated_log"&&f.Type=="L")!=1)
            throw new InvalidOperationException("Backup file inventory incompatible.");
    }
    internal static void VerifyDatabaseFlags(string state,bool trustworthy,bool chaining,bool broker)
    {
        if(state!="ONLINE"||trustworthy||chaining||broker)
            throw new InvalidOperationException("Restored database activation flags incompatible.");
    }
    internal static void VerifyCounts(IReadOnlyDictionary<string,long> baseline,IReadOnlyDictionary<string,long> current,bool rollback)
    {
        if(baseline.Count==0||baseline.Any(x=>x.Value<0||!current.TryGetValue(x.Key,out var now)||now!=x.Value)||
           current.Any(x=>!baseline.ContainsKey(x.Key)&&x.Value!=0)||
           (rollback&&baseline.Count!=current.Count))
            throw new InvalidOperationException("Aggregate row count mismatch.");
    }
}
internal static class PrivateBackupCopyGuards
{
    internal static int Verify()
    {
        const string run="0123456789abcdef0123456789abcdef";
        var identity=PrivateBackupIdentity.Create(run);
        if(identity.Instance!="RAC_Copy58_"+run||identity.Database!="RAC_UpgradeCopy_"+run ||
           Path.GetFileName(identity.Directory)!="RAC-Viso-PrivateLocalCopy-"+run ||
           Path.GetFileName(identity.InstanceDirectory)!=identity.Instance||
           !identity.DataFile.StartsWith(identity.Directory+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||
           !identity.LogFile.StartsWith(identity.Directory+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Expected fixed local identity.");
        Console.WriteLine("PASS fixed GUID identity and private paths");
        void Reject(Action action,string label)
        {
            try{action();}
            catch(InvalidOperationException){Console.WriteLine("PASS "+label);return;}
            throw new InvalidOperationException("Expected rejection: "+label);
        }
        foreach(var invalid in new[]{"MSSQLLocalDB","RAC_Isolated","../outside","0123456789ABCDEF0123456789ABCDEF",new string('0',32),run+"x"})
            Reject(()=>PrivateBackupIdentity.Create(invalid),"noncanonical named instance rejected");
        var header=new CopyBackupHeader("RAC_Isolated",1,16,true,true,288L*1024*1024,55730240,false);
        PrivateBackupMetadata.VerifyHeader(header);
        Console.WriteLine("PASS source header metadata");
        Reject(()=>PrivateBackupMetadata.VerifyHeader(header with{Database="another"}),"wrong source DB rejected");
        Reject(()=>PrivateBackupMetadata.VerifyHeader(header with{SourceMajor=18}),"unsupported source version rejected");
        Reject(()=>PrivateBackupMetadata.VerifyHeader(header with{BackupType=2}),"non-full backup rejected");
        Reject(()=>PrivateBackupMetadata.VerifyHeader(header with{Checksums=false}),"no checksum rejected");
        Reject(()=>PrivateBackupMetadata.VerifyHeader(header with{CopyOnly=false}),"not scheduled copy-only backup rejected");
        Reject(()=>PrivateBackupMetadata.VerifyHeader(header with{SqlEncrypted=true}),"SQL-encrypted backup rejected");
        Reject(()=>PrivateBackupMetadata.VerifyHeader(header with{BackupSize=51L*1024*1024*1024}),"oversize backup rejected");
        CopyBackupFile[] files=[new("RAC_Isolated","D",260L*1024*1024,true,false),new("RAC_Isolated_log","L",28L*1024*1024,true,false)];
        PrivateBackupMetadata.VerifyFiles(files);
        Console.WriteLine("PASS exact two known logical files");
        Reject(()=>PrivateBackupMetadata.VerifyFiles([..files,new("extra","D",1024,true,false)]),"extra logical file rejected");
        Reject(()=>PrivateBackupMetadata.VerifyFiles([files[0],files[1] with{LogicalName="outside"}]),"unknown logical file rejected");
        Reject(()=>PrivateBackupMetadata.VerifyFiles([files[0] with{Tde=true},files[1]]),"TDE thumbprint rejected");
        Reject(()=>PrivateBackupMetadata.VerifyFiles([files[0] with{Present=false},files[1]]),"missing file rejected");
        Reject(()=>PrivateBackupMetadata.VerifyFiles([files[0] with{Size=51L*1024*1024*1024},files[1]]),"oversized restored file rejected");
        PrivateBackupMetadata.VerifyDatabaseFlags("ONLINE",false,false,false);
        Console.WriteLine("PASS restored safe database flags");
        Reject(()=>PrivateBackupMetadata.VerifyDatabaseFlags("RESTORING",false,false,false),"restored database offline rejected");
        Reject(()=>PrivateBackupMetadata.VerifyDatabaseFlags("ONLINE",true,false,false),"restored database trustworthy rejected");
        Reject(()=>PrivateBackupMetadata.VerifyDatabaseFlags("ONLINE",false,true,false),"restored database chaining rejected");
        Reject(()=>PrivateBackupMetadata.VerifyDatabaseFlags("ONLINE",false,false,true),"restored database broker rejected");
        var baseline=new Dictionary<string,long>(StringComparer.Ordinal){{"rac.Example",4}};
        PrivateBackupMetadata.VerifyCounts(baseline,new Dictionary<string,long>(StringComparer.Ordinal){{"rac.Example",4},{"rac.New",0}},false);
        Console.WriteLine("PASS restored aggregate preservation");
        Reject(()=>PrivateBackupMetadata.VerifyCounts(baseline,new Dictionary<string,long>{{"rac.Example",3}},false),"preexisting count drift rejected");
        Reject(()=>PrivateBackupMetadata.VerifyCounts(baseline,new Dictionary<string,long>{{"rac.Example",4},{"rac.New",1}},false),"new nonempty table rejected");
        Reject(()=>PrivateBackupMetadata.VerifyCounts(baseline,new Dictionary<string,long>{{"rac.Example",4},{"rac.New",0}},true),"rollback extra table rejected");
        return 0;
    }
}
