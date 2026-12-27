namespace RAC.MasterCli;

/// <summary>Read-only comparison of literal migration artifacts referenced by
/// two pinned local Git commits. No blob content, EF, SQL or compatibility
/// assessment; incomplete inputs never yield partial differences.</summary>
public static class MasterMigrationCompare
{
    public sealed record Change(string MigrationId,string BaseMigrationBlob,string TargetMigrationBlob,
        string? BaseDesignerBlob,string? TargetDesignerBlob)
    {
        public bool MigrationBlobChanged=>BaseMigrationBlob!=TargetMigrationBlob;
        public bool DesignerBlobChanged=>BaseDesignerBlob!=TargetDesignerBlob;
    }

    public sealed record Report(string BaseCommit,string TargetCommit,string Status,bool ComparisonComplete,
        string? BaseManifestSha256,string? TargetManifestSha256,
        string? BaseModelSnapshotBlob,string? TargetModelSnapshotBlob,bool? ModelSnapshotChanged,
        IReadOnlyList<MasterMigrationManifest.Entry> AddedMigrations,
        IReadOnlyList<MasterMigrationManifest.Entry> RemovedMigrations,
        IReadOnlyList<Change> ModifiedMigrations)
    {
        public bool AncestryVerified=>false;
        public bool EfDiscoveryVerified=>false;
        public bool DatabaseSchemaVerified=>false;
        public bool SourceContentsVerified=>false;
        public bool CompatibilityVerified=>false;
        public bool ExecutionAuthorized=>false;
        public bool DeploymentAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Command(string root,string[] args)
    {
        var (baseCommit,targetCommit)=ParseArguments(args);
        return Query(root,baseCommit,targetCommit);
    }

    internal static (string Base,string Target) ParseArguments(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if(args.Length!=5||args[0]!="comparar-migrations"||args[1]!="--base"||args[3]!="--alvo")
            throw new ArgumentException("Use comparar-migrations --base <sha40> --alvo <sha40>.");
        ValidateCommits(args[2],args[4]);
        return (args[2],args[4]);
    }

    public static Report Query(string root,string baseCommit,string targetCommit)
    {
        // Reject both selectors before accessing any path or repository.
        ValidateCommits(baseCommit,targetCommit);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Report Incomplete()=>new(baseCommit,targetCommit,"INCOMPLETE_MIGRATION_COMPARISON",false,
            null,null,null,null,null,[],[],[]);
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            root=Path.GetFullPath(root);
            if(!MasterArchitectureGuard.SafeRoot(root))return Incomplete();
            // Share the same deadline and aggregate output limit between both
            // pinned manifest projections; no second budget or external diff.
            var git=new MasterPinnedGitMetadata(root,budget.Token);
            var left=MasterMigrationManifest.Query(baseCommit,budget.Token,git);
            if(!Complete(left))return Incomplete();
            var right=baseCommit==targetCommit?left:MasterMigrationManifest.Query(targetCommit,budget.Token,git);
            if(!Complete(right))return Incomplete();

            var before=left.Migrations.ToDictionary(x=>x.MigrationId,StringComparer.Ordinal);
            var after=right.Migrations.ToDictionary(x=>x.MigrationId,StringComparer.Ordinal);
            var added=right.Migrations.Where(x=>!before.ContainsKey(x.MigrationId))
                .OrderBy(x=>x.MigrationId,StringComparer.Ordinal).ToArray();
            var removed=left.Migrations.Where(x=>!after.ContainsKey(x.MigrationId))
                .OrderBy(x=>x.MigrationId,StringComparer.Ordinal).ToArray();
            var modified=left.Migrations.Where(x=>after.ContainsKey(x.MigrationId))
                .Select(x=>new Change(x.MigrationId,x.MigrationBlob,after[x.MigrationId].MigrationBlob,
                    x.DesignerBlob,after[x.MigrationId].DesignerBlob))
                .Where(x=>x.MigrationBlobChanged||x.DesignerBlobChanged)
                .OrderBy(x=>x.MigrationId,StringComparer.Ordinal).ToArray();
            var snapshotChanged=left.ModelSnapshotBlob!=right.ModelSnapshotBlob;
            var changed=snapshotChanged||added.Length>0||removed.Length>0||modified.Length>0;
            budget.Token.ThrowIfCancellationRequested();
            return new(baseCommit,targetCommit,changed?"CHANGED_LITERAL_MIGRATIONS":"UNCHANGED_LITERAL_MIGRATIONS",
                true,left.ManifestSha256,right.ManifestSha256,left.ModelSnapshotBlob,right.ModelSnapshotBlob,
                snapshotChanged,Array.AsReadOnly(added),Array.AsReadOnly(removed),Array.AsReadOnly(modified));
        }
        catch(Exception error) when(error is IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException)
        {return Incomplete();}
    }

    private static void ValidateCommits(string baseCommit,string targetCommit)
    {
        if(!MasterPinnedGitMetadata.IsObjectId(baseCommit)||!MasterPinnedGitMetadata.IsObjectId(targetCommit))
            throw new ArgumentException("Dois commits literais SHA-1 completos em minusculas obrigatorios.");
    }

    private static bool Complete(MasterMigrationManifest.Report report)=>
        report.CommitVerified&&report.ManifestComplete&&report.Status=="MIGRATION_METADATA_ONLY"&&
        report.ManifestSha256 is not null&&report.ModelSnapshotBlob is not null;
}
