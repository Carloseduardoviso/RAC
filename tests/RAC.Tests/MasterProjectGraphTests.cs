using System.Diagnostics;
using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterProjectGraphTests
{
    private const string Domain="src/RAC.Domain/RAC.Domain.csproj";
    private const string Application="src/RAC.Application/RAC.Application.csproj";
    private const string Infrastructure="src/RAC.Infrastructure/RAC.Infrastructure.csproj";
    private const string Api="src/RAC.Api/RAC.Api.csproj";
    private const string Web="src/RAC.Web/RAC.Web.csproj";
    private const string FullRecovery="tools/RAC.FullRecoverySchema/RAC.FullRecoverySchema.csproj";
    private static readonly string[] Known=[Domain,Application,Infrastructure,Api,Web,
        "src/RAC.HistoryResearch/RAC.HistoryResearch.csproj","tests/RAC.Tests/RAC.Tests.csproj",
        "tools/RAC.MasterCli/RAC.MasterCli.csproj","tools/RAC.LocalChecklistSmoke/RAC.LocalChecklistSmoke.csproj",FullRecovery,"tools/RAC.RuntimeUpgradePlan/RAC.RuntimeUpgradePlan.csproj",
        "tools/RAC.AdminSetup/RAC.AdminSetup.csproj","tools/RAC.BinanceSetup/RAC.BinanceSetup.csproj",
        "tools/RAC.SqlTlsProbe/RAC.SqlTlsProbe.csproj","tools/RAC.TestnetSetup/RAC.TestnetSetup.csproj", "tools/RAC.CandidateBootstrap/RAC.CandidateBootstrap.csproj", "tests/RAC.CandidateBootstrap.Tests/RAC.CandidateBootstrap.Tests.csproj","tools/RAC.HostTelemetry/RAC.HostTelemetry.csproj","tools/RAC.PaperRoutingHarness/RAC.PaperRoutingHarness.csproj","tools/RAC.UniversityCohortDemo/RAC.UniversityCohortDemo.csproj"];

    private sealed class Fixture:IDisposable
    {
        public string Root{get;}=Path.Combine(Path.GetTempPath(),"rac-pinned-project-graph-"+Guid.NewGuid().ToString("N"));
        public Fixture()
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(Path.Combine(Root,".gitignore"),"obj/"+Environment.NewLine);
            Git(["init","--quiet","--object-format=sha1"]);
            foreach(var project in Known)Write(project,"<Project Sdk=\"Microsoft.NET.Sdk\"/>");
            Write("RAC.slnx","<Solution>"+string.Concat(Known.Select(p=>$"<Project Path=\"{p}\"/>"))+"</Solution>");
            Project(Application,"""<ProjectReference Include="../RAC.Domain/RAC.Domain.csproj"/>""");
            Project(Infrastructure,"""<ProjectReference Include="../RAC.Application/RAC.Application.csproj"/>""");
            Project(Api,"""<ProjectReference Include="../RAC.Infrastructure/RAC.Infrastructure.csproj"/>""");
        }
        public void Write(string relative,string data)
        {
            var target=Path.Combine(Root,relative);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.WriteAllText(target,data);
        }
        public void Project(string path,string items)=>Write(path,$"<Project><ItemGroup>{items}</ItemGroup></Project>");
        public string Commit()
        {
            Git(["add","--all"]);
            return CommitIndex();
        }
        public string CommitIndex()
        {
            Git(["-c","user.name=Fixture","-c","user.email=fixture@example.invalid","-c","commit.gpgsign=false",
                "-c","core.hooksPath="+(OperatingSystem.IsWindows()?"NUL":"/dev/null"),
                "commit","--quiet","-m","synthetic fixture"]);
            return Git(["rev-parse","HEAD"]);
        }
        public string Git(string[] args,string? stdin=null)
        {
            var start=new ProcessStartInfo("git"){
                WorkingDirectory=Root,UseShellExecute=false,RedirectStandardInput=stdin is not null,
                RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true
            };
            foreach(var key in start.Environment.Keys.Where(x=>x.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)).ToArray())
                start.Environment.Remove(key);
            start.Environment["GIT_CONFIG_NOSYSTEM"]="1";
            start.Environment["GIT_CONFIG_GLOBAL"]=OperatingSystem.IsWindows()?"NUL":"/dev/null";
            start.Environment["GIT_TERMINAL_PROMPT"]="0";
            start.Environment["GIT_ALLOW_PROTOCOL"]="";
            foreach(var arg in args)start.ArgumentList.Add(arg);
            using var process=Process.Start(start)??throw new InvalidOperationException();
            if(stdin is not null){process.StandardInput.Write(stdin);process.StandardInput.Close();}
            var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(10000)){process.Kill(true);throw new TimeoutException("git fixture timeout");}
            Assert.Equal(0,process.ExitCode);return output.GetAwaiter().GetResult().Trim();
        }
        public void Dispose()
        {
            var pending = new Stack<string>();
            pending.Push(Root);
            while (pending.TryPop(out var dir))
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
                {
                    var attrs = File.GetAttributes(entry);
                    if ((attrs & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidOperationException("Unexpected fixture link.");
                    if ((attrs & FileAttributes.Directory) != 0)
                        pending.Push(entry);
                    else if ((attrs & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(entry, attrs & ~FileAttributes.ReadOnly);
                }
            }
            Directory.Delete(Root, true);
        }
    }

    private const string Migrations="src/RAC.Infrastructure/Migrations/";
    private const string MigrationOne="20260101000000_First";
    private const string LegacyMigration="20261122170000_SpotActivityLedger";

    private static void WriteMigration(Fixture f,string id)
    {
        f.Write(Migrations+id+".cs","BODY_PRIVATE_SENTINEL"+new string('x',1_100_000));
        f.Write(Migrations+id+".Designer.cs","DESIGNER_PRIVATE_SENTINEL");
    }
    private static void WriteSnapshot(Fixture f)=>f.Write(Migrations+"RacDbContextModelSnapshot.cs","SNAPSHOT_PRIVATE_SENTINEL");

    [Fact]
    public void Pinned_migration_manifest_reports_only_tree_metadata_and_replays_dirty_checkout()
    {
        using var f=new Fixture();
        WriteMigration(f,MigrationOne);
        f.Write(Migrations+LegacyMigration+".cs","LEGACY_PRIVATE_SENTINEL");
        WriteSnapshot(f);
        var commit=f.Commit();
        var result=MasterMigrationManifest.Query(f.Root,commit);
        Assert.True(result.CommitVerified);Assert.True(result.ManifestComplete);
        Assert.Equal("MIGRATION_METADATA_ONLY",result.Status);
        Assert.Equal(commit,result.CommitId);Assert.Matches("^[0-9A-F]{64}$",result.ManifestSha256!);
        Assert.Equal(new[]{MigrationOne,LegacyMigration},result.Migrations.Select(x=>x.MigrationId));
        Assert.Matches("^[0-9a-f]{40}$",result.Migrations[0].MigrationBlob);
        Assert.Matches("^[0-9a-f]{40}$",result.Migrations[0].DesignerBlob!);
        Assert.Null(result.Migrations[1].DesignerBlob);
        Assert.Matches("^[0-9a-f]{40}$",result.ModelSnapshotBlob!);
        Assert.False(result.EfDiscoveryVerified);Assert.False(result.DatabaseSchemaVerified);
        Assert.False(result.SourceContentsVerified);Assert.False(result.ExecutionAuthorized);
        Assert.DoesNotContain("PRIVATE_SENTINEL",JsonSerializer.Serialize(result));
        f.Write(Migrations+MigrationOne+".cs","new dirty file");
        Assert.Equal(result.ManifestSha256,MasterMigrationManifest.Query(f.Root,commit).ManifestSha256);
        var changed=MasterMigrationManifest.Query(f.Root,f.Commit());
        Assert.NotEqual(result.ManifestSha256,changed.ManifestSha256);
        Assert.NotEqual(result.Migrations[0].MigrationBlob,changed.Migrations[0].MigrationBlob);
        Assert.Equal(result.Migrations[0].DesignerBlob,changed.Migrations[0].DesignerBlob);
    }

    [Fact]
    public void Pinned_migration_manifest_fails_closed_on_missing_or_unexpected_files()
    {
        using var f=new Fixture();
        WriteMigration(f,MigrationOne);WriteSnapshot(f);
        var valid=f.Commit();
        File.Delete(Path.Combine(f.Root,Migrations+MigrationOne+".Designer.cs"));
        var missing=f.Commit();
        AssertIncomplete(MasterMigrationManifest.Query(f.Root,missing));
        WriteMigration(f,MigrationOne);
        f.Write(Migrations+"private-sentinel.sql","PRIVATE_SENTINEL");
        AssertIncomplete(MasterMigrationManifest.Query(f.Root,f.Commit()));
        File.Delete(Path.Combine(f.Root,Migrations+"private-sentinel.sql"));
        File.Delete(Path.Combine(f.Root,Migrations+"RacDbContextModelSnapshot.cs"));
        AssertIncomplete(MasterMigrationManifest.Query(f.Root,f.Commit()));
        Assert.True(MasterMigrationManifest.Query(f.Root,valid).ManifestComplete);
    }

    [Fact]
    public void Pinned_migration_manifest_rejects_bad_dates_or_unsafe_tree_mode_without_disclosure()
    {
        using var f=new Fixture();
        WriteMigration(f,MigrationOne);WriteSnapshot(f);
        var commit=f.Commit();
        WriteMigration(f,"20260230000000_ImpossibleDate");
        AssertIncomplete(MasterMigrationManifest.Query(f.Root,f.Commit()));
        File.Delete(Path.Combine(f.Root,Migrations+"20260230000000_ImpossibleDate.cs"));
        File.Delete(Path.Combine(f.Root,Migrations+"20260230000000_ImpossibleDate.Designer.cs"));
        f.Commit();
        var oid=f.Git(["hash-object","-w","--stdin"],"C:/private-sentinel");
        f.Git(["update-index","--add","--cacheinfo","120000,"+oid+","+Migrations+MigrationOne+".cs"]);
        AssertIncomplete(MasterMigrationManifest.Query(f.Root,f.CommitIndex()));
    }

    [Fact]
    public void Pinned_migration_manifest_accepts_only_canonical_commit_grammar()
    {
        using var f=new Fixture();
        WriteMigration(f,MigrationOne);WriteSnapshot(f);
        var commit=f.Commit();
        foreach(var sha in new[]{"HEAD",commit[..12],commit.ToUpperInvariant(),commit+"^{commit}"})
            Assert.Throws<ArgumentException>(()=>MasterMigrationManifest.Query(f.Root,sha));
        Assert.Throws<InvalidDataException>(()=>MasterMigrationManifest.Query(f.Root,new string('0',40)));
        Assert.Throws<ArgumentException>(()=>MasterMigrationManifest.Command(f.Root,["inventario-migrations","--commit",commit,"--path","private"]));
        Assert.True(MasterMigrationManifest.Command(f.Root,["inventario-migrations","--commit",commit]).ManifestComplete);
    }

    private static void AssertIncomplete(MasterMigrationManifest.Report result)
    {
        Assert.True(result.CommitVerified);Assert.False(result.ManifestComplete);
        Assert.Equal("INCOMPLETE_MIGRATION_METADATA",result.Status);
        Assert.Empty(result.Migrations);Assert.Null(result.ManifestSha256);Assert.Null(result.ModelSnapshotBlob);
        Assert.DoesNotContain("private-sentinel",JsonSerializer.Serialize(result));
    }
    [Fact]
    public void Pinned_commit_graph_is_deterministic_ignores_dirty_checkout_and_supports_direct_reverse_query()
    {
        using var f=new Fixture();
        // A source blob is intentionally bigger than the metadata limit and
        // must not be opened as part of the literal project graph.
        f.Write("src/RAC.Domain/private-sentinel.cs",new string('X',1_100_000)+"PRIVATE_BODY_SENTINEL");
        var first=f.Commit();
        var full=MasterProjectGraph.Query(f.Root,first);
        Assert.True(full.CommitVerified);Assert.True(full.ProjectDiscoveryComplete);Assert.True(full.LiteralGraphCompliant);
        Assert.Equal("LITERAL_GRAPH",full.Status);
        Assert.Equal(first,full.CommitId);Assert.Equal(Known.Length,full.Nodes.Count);Assert.Equal(3,full.Edges.Count);
        Assert.Contains(full.Edges,e=>e.Source==Application&&e.Target==Domain);
        Assert.False(full.EvaluatedBuildGraphVerified);Assert.False(full.DeploymentAuthorized);Assert.False(full.TradingAuthorized);
        Assert.Matches("^[0-9A-F]{64}$",full.GraphSha256!);
        Assert.DoesNotContain("PRIVATE_BODY_SENTINEL",JsonSerializer.Serialize(full));
        Assert.DoesNotContain("private-sentinel",JsonSerializer.Serialize(full));
        f.Project(Application,"""<ProjectReference Include="../outside-private.csproj"/>""");
        var replay=MasterProjectGraph.Query(f.Root,first);
        Assert.Equal(full.GraphSha256,replay.GraphSha256);Assert.Equal(full.Edges,replay.Edges);
        var local=MasterProjectGraph.Query(f.Root,first,Application);
        Assert.Equal(Application,local.Project);Assert.Equal(full.GraphSha256,local.GraphSha256);
        Assert.Equal(new[]{Application,Domain,Infrastructure}.OrderBy(x=>x,StringComparer.Ordinal),local.Nodes);
        Assert.Equal(2,local.Edges.Count);Assert.Contains(local.Edges,e=>e.Source==Application&&e.Target==Domain);
        Assert.Contains(local.Edges,e=>e.Source==Infrastructure&&e.Target==Application);
        f.Project(Api,"""<ProjectReference Include="../RAC.Infrastructure/RAC.Infrastructure.csproj"/><ProjectReference Include="../RAC.Domain/RAC.Domain.csproj"/>""");
        f.Project(Application,"""<ProjectReference Include="../RAC.Domain/RAC.Domain.csproj"/>""");
        var second=f.Commit();
        var changed=MasterProjectGraph.Query(f.Root,second);
        Assert.NotEqual(first,second);Assert.NotEqual(full.GraphSha256,changed.GraphSha256);
        Assert.Equal(4,changed.Edges.Count);Assert.Contains(changed.Edges,e=>e.Source==Api&&e.Target==Domain);
        Assert.Equal(full.GraphSha256,MasterProjectGraph.Query(f.Root,first).GraphSha256);
    }

    [Fact]
    public void Recovery_tool_is_required_even_outside_solution_and_historical_commit_stays_incomplete()
    {
        using var f=new Fixture();
        // Model the previous pinned commit, before this standalone tool existed.
        File.Delete(Path.Combine(f.Root,FullRecovery));
        f.Write("RAC.slnx","<Solution>"+string.Concat(Known.Where(p=>p!=FullRecovery).Select(p=>$"<Project Path=\"{p}\"/>"))+"</Solution>");
        var historic=f.Commit();
        f.Project(FullRecovery,"""<ProjectReference Include="../../src/RAC.Infrastructure/RAC.Infrastructure.csproj"/>""");
        var current=f.Commit();
        var old=MasterProjectGraph.Query(f.Root,historic);
        Assert.True(old.CommitVerified);Assert.False(old.ProjectDiscoveryComplete);
        Assert.Equal("INCOMPLETE_METADATA",old.Status);Assert.Empty(old.Nodes);Assert.Empty(old.Edges);Assert.Null(old.GraphSha256);
        var full=MasterProjectGraph.Query(f.Root,current);
        Assert.True(full.LiteralGraphCompliant);Assert.Equal(Known.Length,full.Nodes.Count);
        Assert.Contains(full.Nodes,p=>p==FullRecovery);
        Assert.Contains(full.Edges,e=>e.Source==FullRecovery&&e.Target==Infrastructure);
        var compare=MasterProjectGraphCompare.Query(f.Root,historic,current);
        Assert.False(compare.ComparisonComplete);Assert.Equal("INCOMPLETE_COMPARISON",compare.Status);
        Assert.Null(compare.BaseGraphSha256);Assert.Null(compare.TargetGraphSha256);
        Assert.Empty(compare.AddedEdges);Assert.Empty(compare.RemovedEdges);Assert.Empty(compare.AffectedProjects);
    }

    [Fact]
    public void Invalid_commit_and_project_queries_are_rejected_without_parsing_paths_or_branch_aliases()
    {
        using var f=new Fixture();var commit=f.Commit();
        foreach(var sha in new[]{"HEAD",commit[..12],commit.ToUpperInvariant(),commit+"^{commit}","--help","a;other"})
            Assert.Throws<ArgumentException>(()=>MasterProjectGraph.Query(f.Root,sha));
        Assert.Throws<InvalidDataException>(()=>MasterProjectGraph.Query(f.Root,new string('0',40)));
        foreach(var project in new[]{"../outside.csproj","src/rac.domain/RAC.Domain.csproj","C:/private/sentinel.csproj",Domain+";"+Application})
            Assert.Throws<ArgumentException>(()=>MasterProjectGraph.Query(f.Root,commit,project));
        Assert.Throws<ArgumentException>(()=>MasterProjectGraph.Command(f.Root,["grafo-projetos","--commit",commit,"--extra","private"]));
        var query=MasterProjectGraph.Command(f.Root,["grafo-projetos","--commit",commit,"--projeto",Domain]);
        Assert.Equal(Domain,query.Project);
    }

    [Fact]
    public void Unknown_project_metadata_and_unsafe_git_modes_are_incomplete_without_partial_graph_or_path_leak()
    {
        using var f=new Fixture();
        f.Write("tools/private-sentinel/Unknown.csproj","<Project/>");
        var unknown=f.Commit();
        var result=MasterProjectGraph.Query(f.Root,unknown);
        Assert.True(result.CommitVerified);Assert.False(result.ProjectDiscoveryComplete);
        Assert.Equal("INCOMPLETE_METADATA",result.Status);Assert.Empty(result.Nodes);Assert.Empty(result.Edges);Assert.Null(result.GraphSha256);
        Assert.DoesNotContain("private-sentinel",JsonSerializer.Serialize(result));
        File.Delete(Path.Combine(f.Root,"tools/private-sentinel/Unknown.csproj"));f.Commit();
        var oid=f.Git(["hash-object","-w","--stdin"],"C:/private/sentinel-target.csproj");
        f.Git(["update-index","--add","--cacheinfo","120000,"+oid+","+Domain]);
        var link=f.CommitIndex();var unsafeMode=MasterProjectGraph.Query(f.Root,link);
        Assert.Equal("INCOMPLETE_METADATA",unsafeMode.Status);Assert.Empty(unsafeMode.Edges);
        Assert.DoesNotContain("sentinel-target",JsonSerializer.Serialize(unsafeMode));
    }

    [Fact]
    public void Conditional_and_extension_metadata_are_not_evaluated_or_falsely_verified()
    {
        using var f=new Fixture();
        f.Project(Application,"""<ProjectReference Include="../RAC.Domain/RAC.Domain.csproj" Condition="'$(Flag)' == 'true'"/>""");
        // Presence alone matters; content is intentionally over the maximum
        // blob size and contains a sentinel, so fetching it would fail.
        f.Write("Directory.Build.props",new string('Z',1_100_000)+"PRIVATE_EXTENSION_SENTINEL");
        var commit=f.Commit();var report=MasterProjectGraph.Query(f.Root,commit);
        Assert.True(report.CommitVerified);Assert.True(report.ProjectDiscoveryComplete);
        Assert.False(report.LiteralGraphCompliant);Assert.Equal("LITERAL_GRAPH_LIMITED",report.Status);
        Assert.Contains("UNEVALUATED_PROJECT_CONSTRUCT:"+Application,report.Findings);
        Assert.Contains("UNEVALUATED_BUILD_EXTENSION:Directory.Build.props",report.Findings);
        Assert.DoesNotContain(report.Edges,e=>e.Source==Application);
        Assert.DoesNotContain("PRIVATE_EXTENSION_SENTINEL",JsonSerializer.Serialize(report));
        Assert.False(report.EvaluatedBuildGraphVerified);
    }

    [Fact]
    public void Oversize_metadata_fails_closed_before_returning_any_edges()
    {
        using var f=new Fixture();f.Write(Domain,new string('X',1_100_000));
        var commit=f.Commit();var report=MasterProjectGraph.Query(f.Root,commit);
        Assert.Equal("INCOMPLETE_METADATA",report.Status);Assert.Empty(report.Edges);Assert.Empty(report.Nodes);Assert.Null(report.GraphSha256);
        Assert.False(report.ProjectDiscoveryComplete);
    }
    [Fact]
    public void Compare_same_literal_graph_different_commits_does_not_report_impact()
    {
        using var f=new Fixture();
        var first=f.Commit();
        f.Write("src/RAC.Domain/synthetic.txt","different commit");
        var second=f.Commit();
        var report=MasterProjectGraphCompare.Query(f.Root,first,second);
        Assert.True(report.ComparisonComplete);
        Assert.Equal("UNCHANGED_LITERAL_GRAPH",report.Status);
        Assert.NotEqual(report.BaseGraphSha256,report.TargetGraphSha256);
        Assert.Empty(report.AddedEdges);Assert.Empty(report.RemovedEdges);Assert.Empty(report.AffectedProjects);
        Assert.False(report.AncestryVerified);Assert.False(report.RuntimeImpactVerified);
        Assert.False(report.DeploymentAuthorized);Assert.False(report.TradingAuthorized);
    }

    [Fact]
    public void Compare_reports_only_exact_edge_changes_and_reverses_direction()
    {
        using var f=new Fixture();var first=f.Commit();
        f.Project(Api,"""<ProjectReference Include="../RAC.Domain/RAC.Domain.csproj"/>""");
        var second=f.Commit();
        var report=MasterProjectGraphCompare.Query(f.Root,first,second);
        Assert.True(report.ComparisonComplete);Assert.Equal("CHANGED_LITERAL_GRAPH",report.Status);
        Assert.Single(report.AddedEdges);Assert.Single(report.RemovedEdges);
        Assert.Contains(report.AddedEdges,e=>e.Source==Api&&e.Target==Domain);
        Assert.Contains(report.RemovedEdges,e=>e.Source==Api&&e.Target==Infrastructure);
        Assert.Equal(new[]{Api,Domain,Infrastructure}.OrderBy(x=>x,StringComparer.Ordinal),report.AffectedProjects);
        var reverse=MasterProjectGraphCompare.Query(f.Root,second,first);
        Assert.Equal(report.AddedEdges,reverse.RemovedEdges);
        Assert.Equal(report.RemovedEdges,reverse.AddedEdges);
        Assert.Equal(report.AffectedProjects,reverse.AffectedProjects);
        Assert.True(MasterProjectGraphCompare.Query(f.Root,first,first).ComparisonComplete);
        Assert.Equal(JsonSerializer.Serialize(report),JsonSerializer.Serialize(MasterProjectGraphCompare.Query(f.Root,first,second)));
    }

    [Fact]
    public void Compare_validates_both_selectors_before_access_and_rejects_extra_options()
    {
        const string sha="0123456789012345678901234567890123456789";
        var missing=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        Assert.Throws<ArgumentException>(()=>MasterProjectGraphCompare.Query(missing,sha,"HEAD"));
        Assert.Throws<ArgumentException>(()=>MasterProjectGraphCompare.Query(missing,"HEAD",sha));
        Assert.Throws<ArgumentException>(()=>MasterProjectGraphCompare.Command(missing,
            ["comparar-grafo-projetos","--alvo",sha,"--base",sha]));
        Assert.Throws<ArgumentException>(()=>MasterProjectGraphCompare.Command(missing,
            ["comparar-grafo-projetos","--base",sha,"--alvo",sha,"--extra"]));
    }

    [Fact]
    public void Compare_incomplete_or_nonliteral_side_returns_no_partial_graph()
    {
        using var f=new Fixture();var first=f.Commit();
        f.Write("tools/private-sentinel/Unknown.csproj","<Project/>");
        var unknown=f.Commit();
        var report=MasterProjectGraphCompare.Query(f.Root,first,unknown);
        Assert.False(report.ComparisonComplete);Assert.Equal("INCOMPLETE_COMPARISON",report.Status);
        Assert.Null(report.BaseGraphSha256);Assert.Null(report.TargetGraphSha256);
        Assert.Empty(report.AddedEdges);Assert.Empty(report.RemovedEdges);Assert.Empty(report.AffectedProjects);
        Assert.DoesNotContain("private-sentinel",JsonSerializer.Serialize(report));
        File.Delete(Path.Combine(f.Root,"tools/private-sentinel/Unknown.csproj"));
        f.Project(Application,"""<ProjectReference Include="../RAC.Domain/RAC.Domain.csproj" Condition="'$(Flag)' == 'true'"/>""");
        var conditional=f.Commit();
        var reverse=MasterProjectGraphCompare.Query(f.Root,conditional,first);
        Assert.False(reverse.ComparisonComplete);Assert.Null(reverse.BaseGraphSha256);Assert.Null(reverse.TargetGraphSha256);
        Assert.Empty(reverse.AddedEdges);Assert.Empty(reverse.RemovedEdges);Assert.Empty(reverse.AffectedProjects);
    }
    [Fact]
    public void Index_rebuild_query_replay_and_change_use_pinned_source_and_no_extra_versions()
    {
        using var f=new Fixture();
        var first=f.Commit();
        var missing=MasterProjectIndex.Read(f.Root,first);
        Assert.Equal("INDEX_UNAVAILABLE",missing.Status);Assert.Empty(missing.Edges);
        Assert.False(Directory.Exists(Path.Combine(f.Root,"obj","rac-brain-project-index")));
        var rebuilt=MasterProjectIndex.Rebuild(f.Root,first);
        Assert.Equal("INDEX_VERIFIED",rebuilt.Status);Assert.True(rebuilt.Changed);
        Assert.True(rebuilt.GitSourceVerified);Assert.Equal(3,rebuilt.Edges.Count);
        Assert.False(rebuilt.DeploymentAuthorized);Assert.False(rebuilt.TradingAuthorized);
        var file=Path.Combine(f.Root,"obj","rac-brain-project-index","index.json");
        var bytes=File.ReadAllBytes(file);
        var time=File.GetLastWriteTimeUtc(file);
        var replay=MasterProjectIndex.Rebuild(f.Root,first);
        Assert.False(replay.Changed);
        Assert.Equal(bytes,File.ReadAllBytes(file));Assert.Equal(time,File.GetLastWriteTimeUtc(file));
        f.Project(Api,"""<ProjectReference Include="../RAC.Domain/RAC.Domain.csproj"/>""");
        var read=MasterProjectIndex.Read(f.Root,first);
        Assert.Equal("INDEX_VERIFIED",read.Status);Assert.False(read.Changed);
        Assert.Equal(rebuilt.GraphSha256,read.GraphSha256);
        var second=f.Commit();
        // Git fixture must not stage the cache.
        var update=MasterProjectIndex.Rebuild(f.Root,second);
        Assert.True(update.Changed);Assert.NotEqual(rebuilt.GraphSha256,update.GraphSha256);
        Assert.Contains(update.Edges,e=>e.Source==Api&&e.Target==Domain);
        Assert.Equal("INDEX_UNAVAILABLE",MasterProjectIndex.Read(f.Root,first).Status);
        Assert.Equal("INDEX_VERIFIED",MasterProjectIndex.Read(f.Root,second).Status);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!,"*.json"));
    }

    [Fact]
    public void Index_tampering_even_with_plausible_digest_requires_explicit_recovery_and_failed_rebuild_preserves_bytes()
    {
        using var f=new Fixture();var first=f.Commit();
        MasterProjectIndex.Rebuild(f.Root,first);
        var file=Path.Combine(f.Root,"obj","rac-brain-project-index","index.json");
        var intact=File.ReadAllBytes(file);
        var forged=System.Text.Encoding.UTF8.GetString(intact)
            .Replace("RAC.Infrastructure/RAC.Infrastructure.csproj","RAC.Domain/RAC.Domain.csproj",StringComparison.Ordinal);
        Assert.NotEqual(System.Text.Encoding.UTF8.GetString(intact),forged);
        File.WriteAllText(file,forged);
        var invalid=MasterProjectIndex.Read(f.Root,first);
        Assert.Equal("INDEX_UNAVAILABLE",invalid.Status);Assert.Empty(invalid.Edges);Assert.Null(invalid.GraphSha256);
        Assert.Equal(forged,File.ReadAllText(file));
        Assert.Equal("INDEX_UNAVAILABLE",MasterProjectIndex.Rebuild(f.Root,new string('0',40)).Status);
        Assert.Equal(forged,File.ReadAllText(file));
        Assert.True(MasterProjectIndex.Rebuild(f.Root,first).Changed);
        Assert.Equal(intact,File.ReadAllBytes(file));
        File.WriteAllText(file,new string('X',300_000));
        Assert.Empty(MasterProjectIndex.Read(f.Root,first).Edges);
        Assert.True(MasterProjectIndex.Rebuild(f.Root,first).Changed);
        Assert.Equal(intact,File.ReadAllBytes(file));
    }

    [Fact]
    public async Task Index_concurrent_rebuilds_are_bounded_and_retain_one_valid_snapshot_without_mixed_output()
    {
        using var f=new Fixture();var first=f.Commit();
        f.Project(Api,"""<ProjectReference Include="../RAC.Domain/RAC.Domain.csproj"/>""");
        var second=f.Commit();
        var results=await Task.WhenAll(Enumerable.Range(0,4).Select(i=>Task.Run(()=>
            MasterProjectIndex.Rebuild(f.Root,i%2==0?first:second))));
        Assert.All(results,result=>Assert.Contains(result.Status,new[]{"INDEX_VERIFIED","INDEX_UNAVAILABLE"}));
        Assert.Contains(results,x=>x.Status=="INDEX_VERIFIED");
        var left=MasterProjectIndex.Read(f.Root,first);
        var right=MasterProjectIndex.Read(f.Root,second);
        Assert.Single(new[]{left,right},x=>x.Status=="INDEX_VERIFIED");
        Assert.Single(new[]{left,right},x=>x.Status=="INDEX_UNAVAILABLE");
        var files=Directory.GetFiles(Path.Combine(f.Root,"obj","rac-brain-project-index"));
        Assert.DoesNotContain(files,p=>Path.GetFileName(p).EndsWith(".tmp",StringComparison.Ordinal));
    }

    [Fact]
    public void Index_rejects_invalid_grammar_and_unsafe_destination_without_writing_or_reading_other_files()
    {
        using var f=new Fixture();var first=f.Commit();
        var missing=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        Assert.Throws<ArgumentException>(()=>MasterProjectIndex.Rebuild(missing,"HEAD"));
        Assert.Throws<ArgumentException>(()=>MasterProjectIndex.Command(missing,
            ["consultar-indice-projetos","--commit",first,"--path","outside"]));
        var dir=Path.Combine(f.Root,"obj","rac-brain-project-index");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(Path.Combine(dir,"index.json"));
        Assert.Equal("INDEX_UNAVAILABLE",MasterProjectIndex.Rebuild(f.Root,first).Status);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(dir,"index.json")));
    }

    [Fact]
    public void Compare_migrations_reports_added_removed_and_body_designer_deltas_in_ordinal_order()
    {
        using var f=new Fixture();
        const string removed="20260102000000_Removed", body="20260103000000_Body", designer="20260104000000_Designer",
            both="20260105000000_Both", added="20260106000000_Added";
        foreach(var id in new[]{MigrationOne,removed,body,designer,both})WriteMigration(f,id);
        WriteSnapshot(f);
        var first=f.Commit();
        File.Delete(Path.Combine(f.Root,Migrations+removed+".cs"));
        File.Delete(Path.Combine(f.Root,Migrations+removed+".Designer.cs"));
        WriteMigration(f,added);
        f.Write(Migrations+body+".cs","BODY_CHANGED_PRIVATE_SENTINEL");
        f.Write(Migrations+designer+".Designer.cs","DESIGNER_CHANGED_PRIVATE_SENTINEL");
        f.Write(Migrations+both+".cs","BOTH_BODY_PRIVATE_SENTINEL");
        f.Write(Migrations+both+".Designer.cs","BOTH_DESIGNER_PRIVATE_SENTINEL");
        f.Write(Migrations+"RacDbContextModelSnapshot.cs","SNAPSHOT_CHANGED_PRIVATE_SENTINEL");
        var second=f.Commit();
        var report=MasterMigrationCompare.Command(f.Root,["comparar-migrations","--base",first,"--alvo",second]);
        Assert.True(report.ComparisonComplete);
        Assert.Equal("CHANGED_LITERAL_MIGRATIONS",report.Status);
        Assert.Equal(first,report.BaseCommit);Assert.Equal(second,report.TargetCommit);
        Assert.Equal(MasterMigrationManifest.Query(f.Root,first).ManifestSha256,report.BaseManifestSha256);
        Assert.Equal(MasterMigrationManifest.Query(f.Root,second).ManifestSha256,report.TargetManifestSha256);
        Assert.Equal(added,Assert.Single(report.AddedMigrations).MigrationId);
        Assert.Equal(removed,Assert.Single(report.RemovedMigrations).MigrationId);
        Assert.Equal(new[]{body,designer,both},report.ModifiedMigrations.Select(x=>x.MigrationId));
        Assert.True(report.ModifiedMigrations[0].MigrationBlobChanged);Assert.False(report.ModifiedMigrations[0].DesignerBlobChanged);
        Assert.False(report.ModifiedMigrations[1].MigrationBlobChanged);Assert.True(report.ModifiedMigrations[1].DesignerBlobChanged);
        Assert.True(report.ModifiedMigrations[2].MigrationBlobChanged);Assert.True(report.ModifiedMigrations[2].DesignerBlobChanged);
        Assert.True(report.ModelSnapshotChanged);
        Assert.NotEqual(report.BaseModelSnapshotBlob,report.TargetModelSnapshotBlob);
        AssertMigrationComparisonNoAuthority(report);
        Assert.DoesNotContain("PRIVATE_SENTINEL",JsonSerializer.Serialize(report));
        var reverse=MasterMigrationCompare.Query(f.Root,second,first);
        Assert.Equal(report.AddedMigrations,reverse.RemovedMigrations);
        Assert.Equal(report.RemovedMigrations,reverse.AddedMigrations);
        Assert.Equal(report.ModifiedMigrations.Select(x=>x.MigrationId),reverse.ModifiedMigrations.Select(x=>x.MigrationId));
        Assert.Equal(report.ModifiedMigrations[0].BaseMigrationBlob,reverse.ModifiedMigrations[0].TargetMigrationBlob);
        Assert.Equal(report.ModifiedMigrations[1].TargetDesignerBlob,reverse.ModifiedMigrations[1].BaseDesignerBlob);
        Assert.Equal(report.BaseModelSnapshotBlob,reverse.TargetModelSnapshotBlob);
        AssertMigrationComparisonNoAuthority(reverse);
    }

    [Fact]
    public void Compare_migrations_different_commits_same_objects_are_unchanged_and_dirty_checkout_is_ignored()
    {
        using var f=new Fixture();WriteMigration(f,MigrationOne);WriteSnapshot(f);
        var first=f.Commit();
        f.Write("src/RAC.Domain/fixture-unrelated.txt","unrelated");
        var second=f.Commit();
        f.Write(Migrations+MigrationOne+".cs","dirty PRIVATE_SENTINEL");
        f.Write(Migrations+"RacDbContextModelSnapshot.cs","dirty snapshot PRIVATE_SENTINEL");
        var report=MasterMigrationCompare.Query(f.Root,first,second);
        Assert.True(report.ComparisonComplete);Assert.Equal("UNCHANGED_LITERAL_MIGRATIONS",report.Status);
        Assert.NotEqual(report.BaseManifestSha256,report.TargetManifestSha256);
        Assert.Equal(report.BaseModelSnapshotBlob,report.TargetModelSnapshotBlob);
        Assert.False(report.ModelSnapshotChanged);
        Assert.Empty(report.AddedMigrations);Assert.Empty(report.RemovedMigrations);Assert.Empty(report.ModifiedMigrations);
        var same=MasterMigrationCompare.Query(f.Root,first,first);
        Assert.True(same.ComparisonComplete);Assert.Equal(same.BaseManifestSha256,same.TargetManifestSha256);
        Assert.False(same.ModelSnapshotChanged);
        Assert.Equal(JsonSerializer.Serialize(report),JsonSerializer.Serialize(MasterMigrationCompare.Query(f.Root,first,second)));
        AssertMigrationComparisonNoAuthority(report);
    }

    [Fact]
    public void Compare_migrations_snapshot_only_changes_are_not_ignored()
    {
        using var f=new Fixture();WriteMigration(f,MigrationOne);WriteSnapshot(f);
        var first=f.Commit();
        f.Write(Migrations+"RacDbContextModelSnapshot.cs","updated snapshot PRIVATE_SENTINEL");
        var second=f.Commit();
        var report=MasterMigrationCompare.Query(f.Root,first,second);
        Assert.True(report.ComparisonComplete);Assert.Equal("CHANGED_LITERAL_MIGRATIONS",report.Status);
        Assert.True(report.ModelSnapshotChanged);
        Assert.Empty(report.AddedMigrations);Assert.Empty(report.RemovedMigrations);Assert.Empty(report.ModifiedMigrations);
        AssertMigrationComparisonNoAuthority(report);
    }

    [Fact]
    public void Compare_migrations_legacy_optional_designer_transition_is_visible()
    {
        using var f=new Fixture();WriteSnapshot(f);
        f.Write(Migrations+LegacyMigration+".cs","legacy");
        var first=f.Commit();
        f.Write(Migrations+LegacyMigration+".Designer.cs","legacy designer");
        var second=f.Commit();
        var change=Assert.Single(MasterMigrationCompare.Query(f.Root,first,second).ModifiedMigrations);
        Assert.Equal(LegacyMigration,change.MigrationId);Assert.Null(change.BaseDesignerBlob);
        Assert.NotNull(change.TargetDesignerBlob);Assert.False(change.MigrationBlobChanged);Assert.True(change.DesignerBlobChanged);
    }

    [Fact]
    public void Compare_migrations_fails_closed_on_incomplete_side_in_either_direction_and_missing_commit()
    {
        using var f=new Fixture();WriteMigration(f,MigrationOne);WriteSnapshot(f);
        var first=f.Commit();
        f.Write(Migrations+"private-sentinel.txt","PRIVATE_SENTINEL");
        var invalid=f.Commit();
        AssertMigrationComparisonIncomplete(MasterMigrationCompare.Query(f.Root,first,invalid));
        AssertMigrationComparisonIncomplete(MasterMigrationCompare.Query(f.Root,invalid,first));
        AssertMigrationComparisonIncomplete(MasterMigrationCompare.Query(f.Root,first,new string('0',40)));
        AssertMigrationComparisonIncomplete(MasterMigrationCompare.Query(f.Root,new string('0',40),first));
    }

    [Fact]
    public void Compare_migrations_rejects_both_selectors_before_access_and_strict_argument_grammar()
    {
        const string sha="0123456789012345678901234567890123456789";
        var missing=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        foreach(var invalid in new[]{"HEAD",sha[..12],sha+"^{commit}","--help","0123456789ABCDEF0123456789ABCDEF01234567"})
        {
            Assert.Throws<ArgumentException>(()=>MasterMigrationCompare.Query(missing,sha,invalid));
            Assert.Throws<ArgumentException>(()=>MasterMigrationCompare.Query(missing,invalid,sha));
        }
        Assert.Throws<ArgumentException>(()=>MasterMigrationCompare.Command(missing,["comparar-migrations","--alvo",sha,"--base",sha]));
        Assert.Throws<ArgumentException>(()=>MasterMigrationCompare.Command(missing,["comparar-migrations","--base",sha,"--alvo",sha,"--path","private"]));
    }

    private static void AssertMigrationComparisonNoAuthority(MasterMigrationCompare.Report result)
    {
        Assert.False(result.AncestryVerified);Assert.False(result.EfDiscoveryVerified);Assert.False(result.DatabaseSchemaVerified);
        Assert.False(result.SourceContentsVerified);Assert.False(result.CompatibilityVerified);Assert.False(result.ExecutionAuthorized);
        Assert.False(result.DeploymentAuthorized);Assert.False(result.TradingAuthorized);
    }

    private static void AssertMigrationComparisonIncomplete(MasterMigrationCompare.Report result)
    {
        Assert.False(result.ComparisonComplete);Assert.Equal("INCOMPLETE_MIGRATION_COMPARISON",result.Status);
        Assert.Null(result.BaseManifestSha256);Assert.Null(result.TargetManifestSha256);
        Assert.Null(result.BaseModelSnapshotBlob);Assert.Null(result.TargetModelSnapshotBlob);Assert.Null(result.ModelSnapshotChanged);
        Assert.Empty(result.AddedMigrations);Assert.Empty(result.RemovedMigrations);Assert.Empty(result.ModifiedMigrations);
        Assert.DoesNotContain("private-sentinel",JsonSerializer.Serialize(result));
        AssertMigrationComparisonNoAuthority(result);
    }

}
