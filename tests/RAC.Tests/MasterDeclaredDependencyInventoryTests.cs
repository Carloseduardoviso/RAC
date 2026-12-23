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
        "tools/RAC.SqlTlsProbe/RAC.SqlTlsProbe.csproj","tools/RAC.TestnetSetup/RAC.TestnetSetup.csproj"];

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
        Assert.Equal(15,a.Projects.Count);Assert.Equal(1,a.DirectDeclarationCount);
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
        Assert.True(report.DeclaredInventoryComplete);Assert.Equal(15,report.Projects.Count);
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
}
