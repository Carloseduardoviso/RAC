using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

/// <summary>Read-only, literal EF migration artifact manifest from a pinned
/// local commit. The filename convention and tree object identity are not a
/// substitute for EF discovery, migration content or operational schema.</summary>
public static class MasterMigrationManifest
{
    private const string Snapshot="RacDbContextModelSnapshot.cs";
    // This historical hand-authored migration declares MigrationAttribute in
    // its own file; it has no companion designer at the pinned baseline.
    private const string LegacyStandalone="20261122170000_SpotActivityLedger";
    private static readonly Regex Name=new(@"\A(?<id>[0-9]{14}_[A-Za-z][A-Za-z0-9_]{0,127})(?<designer>\.Designer)?\.cs\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    public sealed record Entry(string MigrationId,string MigrationBlob,string? DesignerBlob);
    public sealed record Report(string CommitId,bool CommitVerified,string Status,bool ManifestComplete,
        string? ManifestSha256,string? ModelSnapshotBlob,IReadOnlyList<Entry> Migrations)
    {
        public bool EfDiscoveryVerified=>false;
        public bool DatabaseSchemaVerified=>false;
        public bool SourceContentsVerified=>false;
        public bool ExecutionAuthorized=>false;
        public bool DeploymentAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    internal static string ParseArguments(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if(args.Length!=3||args[0]!="inventario-migrations"||args[1]!="--commit"||
            !MasterPinnedGitMetadata.IsObjectId(args[2]))
            throw new ArgumentException("Use inventario-migrations --commit <sha40>.");
        return args[2];
    }

    public static Report Command(string root,string[] args)=>Query(root,ParseArguments(args));

    public static Report Query(string root,string commit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if(!MasterPinnedGitMetadata.IsObjectId(commit))
            throw new ArgumentException("Commit literal SHA-1 completo em minusculas obrigatorio.");
        root=Path.GetFullPath(root);
        if(!MasterArchitectureGuard.SafeRoot(root))
            throw new InvalidDataException("Raiz local insegura.");
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var git=new MasterPinnedGitMetadata(root,budget.Token);
        return Query(commit,budget.Token,git);
    }

    // Internal consumer shares a bounded Git reader and deadline. Public query
    // still validates the root/selector and establishes its own budget.
    internal static Report Query(string commit,CancellationToken ct,MasterPinnedGitMetadata git)
    {
        if(!MasterPinnedGitMetadata.IsObjectId(commit))
            throw new ArgumentException("Commit literal SHA-1 completo em minusculas obrigatorio.");
        git.VerifyCommit(commit);
        Report Incomplete()=>new(commit,true,"INCOMPLETE_MIGRATION_METADATA",false,null,null,[]);
        try
        {
            var paths=git.ReadMigrationTree(commit);
            string? snapshot=null;
            var migrations=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var designers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var (path,blob) in paths)
            {
                ct.ThrowIfCancellationRequested();
                if(path==Snapshot){snapshot=blob;continue;}
                var name=Name.Match(path);
                if(!name.Success)return Incomplete();
                var id=name.Groups["id"].Value;
                if(!DateTime.TryParseExact(id[..14],"yyyyMMddHHmmss",CultureInfo.InvariantCulture,
                    DateTimeStyles.None,out _))return Incomplete();
                var target=name.Groups["designer"].Success?designers:migrations;
                if(!target.TryAdd(id,blob))return Incomplete();
            }
            if(snapshot is null||migrations.Count is <1 or >512||
                designers.Keys.Except(migrations.Keys,StringComparer.Ordinal).Any())return Incomplete();
            var entries=new List<Entry>(migrations.Count);
            foreach(var (id,blob) in migrations.OrderBy(x=>x.Key,StringComparer.Ordinal))
            {
                if(!designers.TryGetValue(id,out var designer)&&id!=LegacyStandalone)return Incomplete();
                entries.Add(new(id,blob,designer));
            }
            var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_LITERAL_MIGRATION_MANIFEST_V1",CommitId=commit,ModelSnapshotBlob=snapshot,
                Migrations=entries,EfDiscoveryVerified=false,DatabaseSchemaVerified=false,
                SourceContentsVerified=false,ExecutionAuthorized=false,DeploymentAuthorized=false,TradingAuthorized=false
            })));
            ct.ThrowIfCancellationRequested();
            return new(commit,true,"MIGRATION_METADATA_ONLY",true,digest,snapshot,entries.AsReadOnly());
        }
        catch(Exception error) when(error is IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException)
        {return Incomplete();}
    }
}
