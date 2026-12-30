using System.Diagnostics;
using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterDeclaredDependencyInventoryTests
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
        public string Root{get;}=Path.Combine(Path.GetTempPath(),"rac-pinned-dependency-inventory-"+Guid.NewGuid().ToString("N"));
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

    [Fact]
    public void Pinned_declared_inventory_ignores_dirty_checkout_and_untracked_resolved_assets()
    {
        using var f=new Fixture();
        f.Project(Api,"""<PackageReference Include="Fixture.Package" Version="1.2.3"><PrivateAssets>all</PrivateAssets></PackageReference>""");
        f.Write("src/RAC.Domain/private-sentinel.cs",new string('X',1_100_000)+"PRIVATE_BODY_SENTINEL");
        var first=f.Commit();
        var a=MasterDeclaredDependencyInventory.Query(f.Root,first);
        Assert.True(a.CommitVerified);Assert.True(a.DeclaredInventoryComplete);
        Assert.Equal("LITERAL_DECLARED_INVENTORY",a.Status);Assert.Equal(first,a.CommitId);
        Assert.Equal(Known.Length,a.Projects.Count);Assert.Equal(1,a.DirectDeclarationCount);
        Assert.Equal("Fixture.Package",a.Projects.Single(p=>p.Project==Api).Packages.Single().PackageId);
        Assert.Equal("1.2.3",a.Projects.Single(p=>p.Project==Api).Packages.Single().DeclaredVersion);
        Assert.Empty(a.Projects.Single(p=>p.Project==Domain).Packages);
        Assert.False(a.ResolvedPackagesVerified);Assert.False(a.TransitiveDependenciesVerified);
        Assert.False(a.FreshnessVerified);Assert.False(a.PackageIntegrityVerified);Assert.False(a.VulnerabilitiesVerified);
        Assert.False(a.DeploymentAuthorized);Assert.False(a.TradingAuthorized);
        Assert.Matches("^[0-9A-F]{64}$",a.InventorySha256!);
        Assert.DoesNotContain("PRIVATE_BODY_SENTINEL",JsonSerializer.Serialize(a));
        f.Project(Api,"""<PackageReference Include="Dirty.Package" Version="9.9.9"/>""");
        f.Write("src/RAC.Api/obj/project.assets.json","PRIVATE_RESOLVED_SENTINEL");
        var before=f.Git(["status","--porcelain"]);
        var replay=MasterDeclaredDependencyInventory.Query(f.Root,first);
        Assert.Equal(JsonSerializer.Serialize(a),JsonSerializer.Serialize(replay));
        Assert.Equal(before,f.Git(["status","--porcelain"]));
        Assert.DoesNotContain("PRIVATE_RESOLVED_SENTINEL",JsonSerializer.Serialize(replay));
        var second=f.Commit();var b=MasterDeclaredDependencyInventory.Query(f.Root,second);
        Assert.NotEqual(first,second);Assert.NotEqual(a.InventorySha256,b.InventorySha256);
        Assert.Equal("Dirty.Package",b.Projects.Single(p=>p.Project==Api).Packages.Single().PackageId);
        Assert.Equal(a.InventorySha256,MasterDeclaredDependencyInventory.Query(f.Root,first).InventorySha256);
    }

    [Theory]
    [InlineData("""<PackageReference Include="Fixture.Package" Version="[1.0.0,2.0.0]"/>""")]
    [InlineData("""<PackageReference Include="Fixture.Package" Version="$(PRIVATE_SENTINEL)"/>""")]
    [InlineData("""<PackageReference Include="Fixture.Package" Version="01.2.3"/>""")]
    [InlineData("""<PackageReference Include="../PRIVATE_SENTINEL" Version="1.2.3"/>""")]
    [InlineData("""<PackageReference Include="Fixture.Package" Version="1.2.3" Condition="'$(PRIVATE_SENTINEL)'=='true'"/>""")]
    [InlineData("""<PackageReference Include="Fixture.Package" Version="1.2.3"/><PackageReference Include="fixture.package" Version="2.3.4"/>""")]
    [InlineData("""<PackageReference Update="Fixture.Package" Version="1.2.3"/>""")]
    [InlineData("""<PackageReference Include="Fixture.Package" Version="1.2.3"><VersionOverride>PRIVATE_SENTINEL</VersionOverride></PackageReference>""")]
    [InlineData("""<PackageReference Include="Fixture.Package" Version="1.2.3"><PrivateAssets>PRIVATE_SENTINEL</PrivateAssets></PackageReference>""")]
    [InlineData("""<PackageReference Include="Fixture.Package" Version="1.2.3"><PrivateAssets Condition="'$(Flag)'=='true'">all</PrivateAssets></PackageReference>""")]
    public void Unevaluated_or_invalid_literal_metadata_fails_closed(string items)
    {
        using var f=new Fixture();f.Project(Api,items);var commit=f.Commit();var r=MasterDeclaredDependencyInventory.Query(f.Root,commit);
        Incomplete(r);
    }

    [Fact]
    public void Extensions_unknown_projects_imports_dtd_and_missing_project_are_not_read_or_exposed()
    {
        using var f=new Fixture();
        f.Write("Directory.Packages.props",new string('X',1_100_000)+"PRIVATE_SENTINEL");
        Incomplete(MasterDeclaredDependencyInventory.Query(f.Root,f.Commit()));
        File.Delete(Path.Combine(f.Root,"Directory.Packages.props"));
        f.Write(Api,"""<Project><Import Project="PRIVATE_SENTINEL"/></Project>""");
        Incomplete(MasterDeclaredDependencyInventory.Query(f.Root,f.Commit()));
        f.Write(Api,"""<!DOCTYPE Project [<!ENTITY x SYSTEM "file:///PRIVATE_SENTINEL">]><Project>&x;</Project>""");
        Incomplete(MasterDeclaredDependencyInventory.Query(f.Root,f.Commit()));
        f.Write(Api,new string('X',1_100_000)+"PRIVATE_SENTINEL");
        Incomplete(MasterDeclaredDependencyInventory.Query(f.Root,f.Commit()));
        f.Project(Api,"""<PackageReference Include="Fixture.Package" Version="1.2.3"/>""");
        f.Write("tools/PRIVATE_SENTINEL/New.csproj","<Project/>");
        Incomplete(MasterDeclaredDependencyInventory.Query(f.Root,f.Commit()));
        File.Delete(Path.Combine(f.Root,"tools/PRIVATE_SENTINEL/New.csproj"));
        File.Delete(Path.Combine(f.Root,Domain));
        Incomplete(MasterDeclaredDependencyInventory.Query(f.Root,f.Commit()));
    }

    [Fact]
    public void Historical_commit_without_required_recovery_tool_remains_incomplete()
    {
        using var f=new Fixture();
        File.Delete(Path.Combine(f.Root,FullRecovery));
        f.Write("RAC.slnx","<Solution>"+string.Concat(Known.Where(p=>p!=FullRecovery).Select(p=>$"<Project Path=\"{p}\"/>"))+"</Solution>");
        var historic=f.Commit();
        f.Project(FullRecovery,"""<ProjectReference Include="../../src/RAC.Infrastructure/RAC.Infrastructure.csproj"/>""");
        var current=f.Commit();
        Incomplete(MasterDeclaredDependencyInventory.Query(f.Root,historic));
        var report=MasterDeclaredDependencyInventory.Query(f.Root,current);
        Assert.True(report.DeclaredInventoryComplete);Assert.Equal(Known.Length,report.Projects.Count);
        Assert.Empty(report.Projects.Single(p=>p.Project==FullRecovery).Packages);
        Assert.False(report.ResolvedPackagesVerified);Assert.False(report.DeploymentAuthorized);
    }

    [Fact]
    public void Exact_cli_grammar_and_commit_identity()
    {
        using var f=new Fixture();var commit=f.Commit();
        foreach(var bad in new[]{"HEAD",commit[..12],commit.ToUpperInvariant(),commit+"^{commit}"})
            Assert.Throws<ArgumentException>(()=>MasterDeclaredDependencyInventory.Query(f.Root,bad));
        Assert.Throws<InvalidDataException>(()=>MasterDeclaredDependencyInventory.Query(f.Root,new string('0',40)));
        Assert.Throws<ArgumentException>(()=>MasterDeclaredDependencyInventory.Command(f.Root,["inventario-dependencias-declaradas","--commit",commit,"--extra","PRIVATE_SENTINEL"]));
        Assert.Throws<ArgumentException>(()=>MasterDeclaredDependencyInventory.Command(f.Root,["inventario-dependencias-declaradas","--commit",commit,"--commit",commit]));
        Assert.True(MasterDeclaredDependencyInventory.Command(f.Root,["inventario-dependencias-declaradas","--commit",commit]).DeclaredInventoryComplete);
    }

    [Fact]
    public void Bounded_count_unknown_solution_path_and_conditional_group_fail_closed()
    {
        using var f=new Fixture();
        f.Project(Api,string.Concat(Enumerable.Range(0,129).Select(i=>$"<PackageReference Include=\"Fixture.Package{i}\" Version=\"1.2.3\"/>")));
        Incomplete(MasterDeclaredDependencyInventory.Query(f.Root,f.Commit()));
        f.Write(Api,"""<Project><ItemGroup Condition="'$(Flag)'=='true'"><PackageReference Include="Fixture.Package" Version="1.2.3"/></ItemGroup></Project>""");
        Incomplete(MasterDeclaredDependencyInventory.Query(f.Root,f.Commit()));
        f.Project(Api,"""<PackageReference Include="Fixture.Package" Version="1.2.3"/>""");
        f.Write("RAC.slnx","""<Solution><Project Path="../PRIVATE_SENTINEL.csproj"/></Solution>""");
        Incomplete(MasterDeclaredDependencyInventory.Query(f.Root,f.Commit()));
    }

    private static void Incomplete(MasterDeclaredDependencyInventory.Report r)
    {
        Assert.True(r.CommitVerified);Assert.False(r.DeclaredInventoryComplete);
        Assert.Equal("INCOMPLETE_METADATA",r.Status);Assert.Empty(r.Projects);Assert.Equal(0,r.DirectDeclarationCount);
        Assert.Null(r.InventorySha256);
        Assert.DoesNotContain("PRIVATE_SENTINEL",JsonSerializer.Serialize(r),StringComparison.OrdinalIgnoreCase);
    }

    private const string CachedApi="src/RAC.Api/obj/project.assets.json";
    private const string GraphFixture="""
        {
          "version":3,
          "targets":{
            "net10.0":{
              "Fixture.Package/1.2.3":{"type":"package","dependencies":{"Fixture.Dependency":"2.0.0"}},
              "Fixture.Dependency/2.0.0":{"type":"package"},
              "RAC.Application/1.0.0":{"type":"project","dependencies":{"Fixture.Package":"1.2.3"}}
            }
          },
          "libraries":{
            "Fixture.Package/1.2.3":{"type":"package","path":"PRIVATE_PACKAGE_PATH","files":["PRIVATE_FILE"]},
            "Fixture.Dependency/2.0.0":{"type":"package","sha512":"PRIVATE_INTEGRITY_SENTINEL"},
            "RAC.Application/1.0.0":{"type":"project","path":"PRIVATE_PROJECT_PATH","msbuildProject":"PRIVATE_MSBUILD_PATH"}
          },
          "packageFolders":{"PRIVATE_FOLDER":{}},
          "project":{"restore":{"projectName":"RAC.Api","projectPath":"PRIVATE_RESTORE_PATH","sources":{"https://PRIVATE_SOURCE":{}}},
            "frameworks":{"net10.0":{"dependencies":{"Fixture.Package":{"target":"Package","version":"[1.2.3, )"}}}}},
          "logs":[{"message":"PRIVATE_LOG"}]
        }
        """;

    [Fact]
    public void Cache_graph_projects_only_resolved_target_nodes_edges_and_no_provenance_claim()
    {
        using var f=new Fixture();
        f.Project(Api,"""<PackageReference Include="Fixture.Package" Version="1.2.3"/>""");
        var commit=f.Commit();f.Write(CachedApi,GraphFixture);
        var before=f.Git(["status","--porcelain"]);
        var report=MasterResolvedCacheGraph.Query(f.Root,commit,Api);
        Assert.Equal("CACHE_TARGET_GRAPH_OBSERVED",report.Status);
        Assert.Equal(commit,report.ComparisonCommit);Assert.True(report.ComparisonCommitVerified);
        Assert.True(report.CacheGraphObserved);Assert.True(report.DirectDeclarationsMatch);
        Assert.Equal(Api,report.Project);Assert.Equal(1,report.TargetCount);Assert.Equal(2,report.PackageNodeCount);
        Assert.Equal(1,report.ProjectNodeCount);Assert.Equal(2,report.EdgeCount);
        var target=Assert.Single(report.Targets);Assert.Equal("net10.0",target.Target);
        var direct=Assert.Single(target.Nodes,x=>x.DirectDeclared);Assert.Equal("Fixture.Package",direct.Name);
        Assert.Equal("1.2.3",direct.Version);Assert.Equal("PACKAGE",direct.Kind);
        var dependency=Assert.Single(target.Edges,x=>x.FromName=="Fixture.Package");
        Assert.Equal("Fixture.Dependency",dependency.ToName);Assert.Equal("2.0.0",dependency.ToVersion);
        var project=Assert.Single(target.Nodes,x=>x.Kind=="PROJECT");Assert.Equal("RAC.Application",project.Name);
        Assert.False(project.DirectDeclared);
        Assert.False(report.ArtifactCommitBindingVerified);Assert.False(report.FreshnessVerified);
        Assert.False(report.PackageIntegrityVerified);Assert.False(report.LicensesVerified);Assert.False(report.VulnerabilitiesVerified);
        Assert.False(report.RuntimeGraphVerified);Assert.False(report.DeploymentAuthorized);Assert.False(report.TradingAuthorized);
        Assert.Matches("^[0-9A-F]{64}$",report.ProjectionSha256!);
        var json=JsonSerializer.Serialize(report);Assert.DoesNotContain("PRIVATE_",json);Assert.DoesNotContain(f.Root,json);
        Assert.Equal(json,JsonSerializer.Serialize(MasterResolvedCacheGraph.Query(f.Root,commit,Api)));
        Assert.Equal(before,f.Git(["status","--porcelain"]));
    }

    [Fact]
    public void Cache_graph_digest_is_order_independent_and_ignores_unprojected_metadata()
    {
        using var f=new Fixture();f.Project(Api,"""<PackageReference Include="Fixture.Package" Version="1.2.3"/>""");
        var commit=f.Commit();f.Write(CachedApi,GraphFixture);
        var first=MasterResolvedCacheGraph.Query(f.Root,commit,Api);
        var root=System.Text.Json.Nodes.JsonNode.Parse(GraphFixture)!.AsObject();
        foreach(var key in new[]{"targets","libraries"})
        {
            var obj=root[key]!.AsObject();
            if(key=="targets")obj=obj["net10.0"]!.AsObject();
            var values=obj.Reverse().Select(x=>(x.Key,x.Value!.DeepClone())).ToArray();
            obj.Clear();foreach(var (k,v) in values)obj[k]=v;
        }
        root["packageFolders"]=System.Text.Json.Nodes.JsonNode.Parse("""{"ANOTHER_PRIVATE_FOLDER":{}}""");
        f.Write(CachedApi,root.ToJsonString());
        var replay=MasterResolvedCacheGraph.Query(f.Root,commit,Api);
        Assert.True(first.CacheGraphObserved);Assert.Equal(JsonSerializer.Serialize(first),JsonSerializer.Serialize(replay));
    }

    [Fact]
    public void Cache_graph_rejects_incomplete_or_ambiguous_metadata_without_partial_projection()
    {
        using var f=new Fixture();f.Project(Api,"""<PackageReference Include="Fixture.Package" Version="1.2.3"/>""");
        var commit=f.Commit();
        foreach(var invalid in new[]{
            GraphFixture.Replace("\"version\":3","\"version\":9"),
            GraphFixture.Replace("\"version\":3","\"version\":3,\"version\":3"),
            GraphFixture.Replace("\"Fixture.Dependency\":\"2.0.0\"","\"Missing.Dependency\":\"2.0.0\""),
            GraphFixture.Replace("\"Fixture.Dependency\":\"2.0.0\"","\"Fixture.Dependency\":{}"),
            GraphFixture.Replace("\"Fixture.Dependency/2.0.0\":{\"type\":\"package\"}","\"Fixture.Dependency/2.0.0\":{\"type\":\"package\",\"dependencies\":{\"Fixture.Package\":\"1.2.3\"}}"),
            GraphFixture.Replace("\"Fixture.Dependency/2.0.0\":{\"type\":\"package\"}","\"Fixture.Dependency/2.0.0\":{\"type\":\"package\"},\"fixture.dependency/2.0.0\":{\"type\":\"package\"}"),
            GraphFixture.Replace("RAC.Application/1.0.0","UNKNOWN_PROJECT/1.0.0"),
            GraphFixture.Replace("Fixture.Package/1.2.3","Fixture.Package/9.9.9"),
            GraphFixture.Replace("\"type\":\"project\",\"path\"","\"type\":\"package\",\"path\""),
            GraphFixture.Replace("\"projectName\":\"RAC.Api\"","\"projectName\":\"PRIVATE_OTHER\""),
            GraphFixture.Replace("net10.0","PRIVATE_PATH/../../x"),
            GraphFixture.Replace("\"Fixture.Package\":{\"target\":\"Package\",\"version\":\"[1.2.3, )\"}","\"Unlisted.Package\":{\"target\":\"Package\",\"version\":\"[1.2.3, )\"}"),
            new string('x',1_048_577)})
        {
            f.Write(CachedApi,invalid);
            var report=MasterResolvedCacheGraph.Query(f.Root,commit,Api);
            Assert.False(report.CacheGraphObserved);Assert.False(report.DirectDeclarationsMatch);
            Assert.Null(report.ProjectionSha256);Assert.Empty(report.Targets);
            Assert.Equal(0,report.TargetCount);Assert.Equal(0,report.EdgeCount);
            Assert.DoesNotContain("PRIVATE_",JsonSerializer.Serialize(report));
        }
    }

    [Fact]
    public void Cache_graph_missing_is_distinct_from_complete_empty_target_and_selector_is_fixed()
    {
        using var f=new Fixture();var commit=f.Commit();
        var missing=MasterResolvedCacheGraph.Query(f.Root,commit,Domain);
        Assert.False(missing.CacheGraphObserved);Assert.Equal("CACHE_METADATA_MISSING",missing.Status);
        f.Write("src/RAC.Domain/obj/project.assets.json","""
            {"version":3,"targets":{"net10.0":{}},"libraries":{},
             "project":{"restore":{"projectName":"RAC.Domain"},"frameworks":{"net10.0":{}}}}
            """);
        var empty=MasterResolvedCacheGraph.Command(f.Root,["grafo-dependencias-cache","--commit",commit,"--project",Domain]);
        Assert.True(empty.CacheGraphObserved);Assert.True(empty.DirectDeclarationsMatch);Assert.Equal(1,empty.TargetCount);
        Assert.Equal(0,empty.PackageNodeCount);Assert.Equal(0,empty.ProjectNodeCount);Assert.Equal(0,empty.EdgeCount);
        Assert.Throws<ArgumentException>(()=>MasterResolvedCacheGraph.Query(f.Root,commit,"../PRIVATE_PATH.csproj"));
        Assert.Throws<ArgumentException>(()=>MasterResolvedCacheGraph.Command(f.Root,["grafo-dependencias-cache","--project",Domain,"--commit",commit]));
        Assert.Throws<ArgumentException>(()=>MasterResolvedCacheGraph.Query(f.Root,"HEAD",Domain));
    }

    private static string Digest(byte[] bytes) => Convert.ToBase64String(System.Security.Cryptography.SHA512.HashData(bytes));
    private static string PackagePath(string cache,string name,string version)
    {
        var key=name.ToLowerInvariant();
        return Path.Combine(cache,key,version,key+"."+version+".nupkg");
    }
    private static void PutArchive(string cache,string name,string version,byte[] bytes)
    {
        var path=PackagePath(cache,name,version);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path,bytes);
        File.WriteAllText(path+".sha512",Digest(bytes));
    }
    // Deterministic ZIP bytes, with optional fictitious signature-format entry.
    // This is NOT a signed/trusted certificate fixture; NuGet computes its
    // unsigned content hash from the archive layout without authenticating it.
    private static byte[] Archive(byte value,byte? signature=null)
    {
        using var stream=new MemoryStream();
        using(var zip=new System.IO.Compression.ZipArchive(stream,System.IO.Compression.ZipArchiveMode.Create,true))
        {
            var e=zip.CreateEntry("fixture.txt",System.IO.Compression.CompressionLevel.NoCompression);
            e.LastWriteTime=new DateTimeOffset(2026,1,1,0,0,0,TimeSpan.Zero);
            using var s=e.Open();s.WriteByte(value);
        }
        if(signature is byte signatureByte)
        {
            using var zip=new System.IO.Compression.ZipArchive(stream,System.IO.Compression.ZipArchiveMode.Update,true);
            var e=zip.CreateEntry(".signature.p7s",System.IO.Compression.CompressionLevel.NoCompression);
            e.LastWriteTime=new DateTimeOffset(2026,1,1,0,0,0,TimeSpan.Zero);
            using var s=e.Open();s.WriteByte(signatureByte);
        }
        return stream.ToArray();
    }

    private static string IntegrityFixture(string firstHash,string secondHash)
    {
        var root=System.Text.Json.Nodes.JsonNode.Parse(GraphFixture)!.AsObject();
        var libraries=root["libraries"]!.AsObject();
        libraries["Fixture.Package/1.2.3"]!["sha512"]=firstHash;
        libraries["Fixture.Dependency/2.0.0"]!["sha512"]=secondHash;
        return root.ToJsonString();
    }
    private static void AssertIntegrityRefused(MasterCachePackageIntegrity.Report r,string status)
    {
        Assert.Equal(status,r.Status);
        Assert.False(r.ArchiveComparisonComplete);Assert.False(r.ArchiveBytesMatchDeclaredSha512);
        Assert.False(r.ContentHashesMatchDeclaredSha512);Assert.False(r.ArchiveBytesMatchSidecarSha512);
        Assert.Empty(r.Packages);Assert.Null(r.ManifestSha256);
        Assert.False(r.ArtifactCommitBindingVerified);Assert.False(r.PublisherAuthenticityVerified);
        Assert.False(r.FreshnessVerified);Assert.False(r.PackageIntegrityVerified);
        Assert.False(r.LicensesVerified);Assert.False(r.VulnerabilitiesVerified);Assert.False(r.DeploymentAuthorized);Assert.False(r.TradingAuthorized);
        Assert.DoesNotContain("PRIVATE_",JsonSerializer.Serialize(r),StringComparison.Ordinal);
    }

    [Fact]
    public void Cache_package_integrity_matches_transitive_archive_bytes_without_attesting_release()
    {
        using var f=new Fixture();
        f.Project(Api,"""<PackageReference Include="Fixture.Package" Version="1.2.3"/>""");
        var commit=f.Commit();var cache=Path.Combine(f.Root,"obj","synthetic-cache");
        byte[] first=Archive(1),second=Archive(2);
        f.Write(CachedApi,IntegrityFixture(Digest(first),Digest(second)));
        PutArchive(cache,"Fixture.Package","1.2.3",first);
        PutArchive(cache,"Fixture.Dependency","2.0.0",second);
        var gitStatus=f.Git(["status","--porcelain"]);
        var report=MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache);
        Assert.Equal("CACHE_CONTENT_HASHES_MATCH",report.Status);
        Assert.True(report.ComparisonCommitVerified);Assert.True(report.CacheGraphObserved);
        Assert.True(report.ArchiveComparisonComplete);Assert.True(report.ArchiveBytesMatchDeclaredSha512);
        Assert.True(report.ContentHashesMatchDeclaredSha512);Assert.True(report.ArchiveBytesMatchSidecarSha512);
        Assert.All(report.Packages,row=>{Assert.False(row.SignatureEntryObserved);Assert.Equal(row.ContentSha512,row.RawArchiveSha512);});
        Assert.Equal(2,report.PackageCount);Assert.Equal(first.Length+second.Length,report.ArchiveBytes);
        Assert.Equal("Fixture.Dependency",report.Packages[0].Name);
        Assert.Equal(Digest(second),report.Packages[0].Sha512);
        Assert.False(report.Packages[0].DirectDeclared);Assert.True(report.Packages[1].DirectDeclared);
        Assert.False(report.ArtifactCommitBindingVerified);Assert.False(report.PublisherAuthenticityVerified);
        Assert.False(report.FreshnessVerified);Assert.False(report.PackageIntegrityVerified);Assert.False(report.LicensesVerified);
        Assert.False(report.VulnerabilitiesVerified);Assert.False(report.DeploymentAuthorized);Assert.False(report.TradingAuthorized);
        Assert.Matches("^[A-F0-9]{64}$",report.ManifestSha256!);
        var json=JsonSerializer.Serialize(report);
        Assert.DoesNotContain("PRIVATE_",json);Assert.DoesNotContain(f.Root,json);
        Assert.Equal(json,JsonSerializer.Serialize(MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache)));
        Assert.Equal(gitStatus,f.Git(["status","--porcelain"]));
        Assert.Throws<ArgumentException>(()=>MasterCachePackageIntegrity.Command(f.Root,["inventario-pacotes-cache","--commit",commit,"--project",Api,"--cache",cache]));
    }

    [Fact]
    public void Cache_package_integrity_refuses_missing_mismatch_malformed_and_oversized_without_partial_manifest()
    {
        using var f=new Fixture();
        f.Project(Api,"""<PackageReference Include="Fixture.Package" Version="1.2.3"/>""");
        var commit=f.Commit();var cache=Path.Combine(f.Root,"obj","synthetic-cache");
        byte[] first=Archive(1),second=Archive(2);
        PutArchive(cache,"Fixture.Package","1.2.3",first);
        f.Write(CachedApi,IntegrityFixture(Digest(first),Digest(second)));
        AssertIntegrityRefused(MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache),"CACHE_ARCHIVE_UNAVAILABLE");
        PutArchive(cache,"Fixture.Dependency","2.0.0",Archive(3));
        AssertIntegrityRefused(MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache),"CACHE_CONTENT_HASH_MISMATCH");
        PutArchive(cache,"Fixture.Dependency","2.0.0",second);
        foreach(var malformed in new[]{"PRIVATE_MALFORMED_HASH"," "+Digest(second),Digest(second).TrimEnd('='),"sha512-"+Digest(second)})
        {
            f.Write(CachedApi,IntegrityFixture(Digest(first),malformed));
            AssertIntegrityRefused(MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache),"CACHE_HASH_CLAIMS_INVALID");
        }
        f.Write(CachedApi,IntegrityFixture(Digest(first),Digest(second)));
        using(var file=File.OpenWrite(PackagePath(cache,"Fixture.Dependency","2.0.0")))file.SetLength(64L*1024*1024+1);
        AssertIntegrityRefused(MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache),"CACHE_ARCHIVE_LIMIT_EXCEEDED");
    }

    [Fact]
    public void Signed_format_content_hash_matches_unsigned_archive_but_not_raw_sidecar()
    {
        using var f=new Fixture();
        f.Project(Api,"""<PackageReference Include="Fixture.Package" Version="1.2.3"/>""");
        var commit=f.Commit();var cache=Path.Combine(f.Root,"obj","synthetic-cache");
        var unsigned=Archive(11);var signed=Archive(11,99);var dependency=Archive(22);
        Assert.NotEqual(Digest(unsigned),Digest(signed));
        PutArchive(cache,"Fixture.Package","1.2.3",signed);
        PutArchive(cache,"Fixture.Dependency","2.0.0",dependency);
        f.Write(CachedApi,IntegrityFixture(Digest(unsigned),Digest(dependency)));
        var r=MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache);
        Assert.Equal("CACHE_CONTENT_HASHES_MATCH",r.Status);
        Assert.True(r.ArchiveComparisonComplete);
        Assert.False(r.ArchiveBytesMatchDeclaredSha512);
        Assert.True(r.ContentHashesMatchDeclaredSha512);
        Assert.True(r.ArchiveBytesMatchSidecarSha512);
        var row=Assert.Single(r.Packages,x=>x.DirectDeclared);
        Assert.Equal(Digest(unsigned),row.ContentSha512);
        Assert.Equal(Digest(signed),row.RawArchiveSha512);
        Assert.True(row.SignatureEntryObserved);
        Assert.False(r.PublisherAuthenticityVerified);
        Assert.False(r.PackageIntegrityVerified);

        // Changing content, even with a refreshed matching raw sidecar,
        // must fail the original graph claim; no partial rows or manifest.
        PutArchive(cache,"Fixture.Package","1.2.3",Archive(12,99));
        AssertIntegrityRefused(MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache),"CACHE_CONTENT_HASH_MISMATCH");

        // Matching content claim alone must not hide a stale raw sidecar.
        PutArchive(cache,"Fixture.Package","1.2.3",signed);
        File.WriteAllText(PackagePath(cache,"Fixture.Package","1.2.3")+".sha512",Digest(unsigned));
        AssertIntegrityRefused(MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache),"CACHE_ARCHIVE_SIDECAR_MISMATCH");
    }

    [Fact]
    public void Cache_package_integrity_refuses_bad_sidecar_and_invalid_zip_even_if_raw_claim_matches()
    {
        using var f=new Fixture();
        f.Project(Api,"""<PackageReference Include="Fixture.Package" Version="1.2.3"/>""");
        var commit=f.Commit();var cache=Path.Combine(f.Root,"obj","synthetic-cache");
        var first=Archive(11);var second=Archive(22);
        PutArchive(cache,"Fixture.Package","1.2.3",first);
        PutArchive(cache,"Fixture.Dependency","2.0.0",second);
        f.Write(CachedApi,IntegrityFixture(Digest(first),Digest(second)));
        var sidecar=PackagePath(cache,"Fixture.Package","1.2.3")+".sha512";
        File.WriteAllText(sidecar,Digest(first)+" ");
        AssertIntegrityRefused(MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache),"CACHE_ARCHIVE_SIDECAR_INVALID");
        File.Delete(sidecar);
        AssertIntegrityRefused(MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache),"CACHE_ARCHIVE_SIDECAR_UNAVAILABLE");
        byte[] fake=[1,2,3,4];
        PutArchive(cache,"Fixture.Package","1.2.3",fake);
        f.Write(CachedApi,IntegrityFixture(Digest(fake),Digest(second)));
        AssertIntegrityRefused(MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache),"CACHE_CONTENT_HASH_UNAVAILABLE");
    }

    [Fact]
    public void Cache_package_integrity_uses_only_fixed_tokens_and_refuses_empty_or_invalid_graph()
    {
        using var f=new Fixture();
        f.Project(Api,"""<PackageReference Include="Fixture.Package" Version="1.2.3"/>""");
        var commit=f.Commit();var cache=Path.Combine(f.Root,"obj","synthetic-cache");
        Directory.CreateDirectory(cache);
        AssertIntegrityRefused(MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache),"CACHE_GRAPH_UNAVAILABLE");
        f.Write(CachedApi,IntegrityFixture(Digest([1]),Digest([2])).Replace("Fixture.Dependency","CON.secret"));
        AssertIntegrityRefused(MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache),"CACHE_HASH_CLAIMS_INVALID");
        f.Write("src/RAC.Domain/obj/project.assets.json","""
            {"version":3,"targets":{"net10.0":{}},"libraries":{},
             "project":{"restore":{"projectName":"RAC.Domain"},"frameworks":{"net10.0":{}}}}
            """);
        var empty=MasterCachePackageIntegrity.Query(f.Root,commit,Domain,cache);
        Assert.Equal("CACHE_GRAPH_NO_PACKAGES",empty.Status);
        Assert.True(empty.ArchiveComparisonComplete);Assert.False(empty.ArchiveBytesMatchDeclaredSha512);
        Assert.Equal(0,empty.PackageCount);Assert.Empty(empty.Packages);
        Assert.Throws<ArgumentException>(()=>MasterCachePackageIntegrity.Query(f.Root,commit,"../PRIVATE_PATH.csproj",cache));
    }

    [Fact]
    public void Cache_package_integrity_refuses_reparse_ancestors()
    {
        using var f=new Fixture();
        f.Project(Api,"""<PackageReference Include="Fixture.Package" Version="1.2.3"/>""");
        var commit=f.Commit();var cache=Path.Combine(f.Root,"obj","synthetic-cache");
        var target=Path.Combine(f.Root,"obj","synthetic-target");
        Directory.CreateDirectory(cache);Directory.CreateDirectory(target);
        PutArchive(target,"Fixture.Package","1.2.3",Archive(1));PutArchive(cache,"Fixture.Dependency","2.0.0",Archive(2));
        f.Write(CachedApi,IntegrityFixture(Digest(Archive(1)),Digest(Archive(2))));
        var reparse=Path.Combine(cache,"fixture.package");
        if(OperatingSystem.IsWindows())
        {
            var start=new ProcessStartInfo("cmd.exe") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            start.ArgumentList.Add("/d");start.ArgumentList.Add("/c");
            start.ArgumentList.Add("mklink");start.ArgumentList.Add("/J");start.ArgumentList.Add(reparse);start.ArgumentList.Add(Path.Combine(target,"fixture.package"));
            using var cmd=Process.Start(start)!;
            Assert.True(cmd.WaitForExit(10000));Assert.Equal(0,cmd.ExitCode);
        }
        else Directory.CreateSymbolicLink(reparse,Path.Combine(target,"fixture.package"));
        try
        {
            AssertIntegrityRefused(MasterCachePackageIntegrity.Query(f.Root,commit,Api,cache),"CACHE_ARCHIVE_UNAVAILABLE");
        }
        finally { Directory.Delete(reparse,false); }
    }

}
