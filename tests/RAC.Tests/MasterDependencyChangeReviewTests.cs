using System.Diagnostics;
using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterDependencyChangeReviewTests
{
    private const string Api="src/RAC.Api/RAC.Api.csproj";
    private const string Domain="src/RAC.Domain/RAC.Domain.csproj";
    private static readonly string[] Known=[
        Api,Domain,"src/RAC.Application/RAC.Application.csproj","src/RAC.Infrastructure/RAC.Infrastructure.csproj",
        "src/RAC.Web/RAC.Web.csproj","src/RAC.HistoryResearch/RAC.HistoryResearch.csproj","tests/RAC.Tests/RAC.Tests.csproj",
        "tools/RAC.MasterCli/RAC.MasterCli.csproj","tools/RAC.LocalChecklistSmoke/RAC.LocalChecklistSmoke.csproj",
        "tools/RAC.FullRecoverySchema/RAC.FullRecoverySchema.csproj","tools/RAC.RuntimeUpgradePlan/RAC.RuntimeUpgradePlan.csproj",
        "tools/RAC.AdminSetup/RAC.AdminSetup.csproj","tools/RAC.BinanceSetup/RAC.BinanceSetup.csproj",
        "tools/RAC.SqlTlsProbe/RAC.SqlTlsProbe.csproj","tools/RAC.TestnetSetup/RAC.TestnetSetup.csproj", "tools/RAC.CandidateBootstrap/RAC.CandidateBootstrap.csproj", "tests/RAC.CandidateBootstrap.Tests/RAC.CandidateBootstrap.Tests.csproj","tools/RAC.HostTelemetry/RAC.HostTelemetry.csproj","tools/RAC.PaperRoutingHarness/RAC.PaperRoutingHarness.csproj","tools/RAC.UniversityCohortDemo/RAC.UniversityCohortDemo.csproj"];

    private sealed class Fixture:IDisposable
    {
        public string Root{get;}=Path.Combine(Path.GetTempPath(),"rac-dependency-change-"+Guid.NewGuid().ToString("N"));
        public Fixture()
        {
            Directory.CreateDirectory(Root);
            Git(["init","--quiet","--object-format=sha1"]);
            foreach(var project in Known)Write(project,"<Project Sdk=\"Microsoft.NET.Sdk\"/>");
            Solution(Known);
        }
        public void Write(string relative,string content)
        {
            var target=Path.Combine(Root,relative);Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target,content);
        }
        public void Solution(string[] known)=>Write("RAC.slnx","<Solution>"+string.Concat(known.Select(p=>$"<Project Path=\"{p}\"/>"))+"</Solution>");
        public void Project(params (string Name,string Version)[] packages)=>Write(Api,
            "<Project><ItemGroup>"+string.Concat(packages.Select(p=>$"<PackageReference Include=\"{p.Name}\" Version=\"{p.Version}\"/>"))+"</ItemGroup></Project>");
        public string Commit()
        {
            Git(["add","--all"]);
            Git(["-c","user.name=Fixture","-c","user.email=fixture@example.invalid","-c","commit.gpgsign=false",
                "-c","core.hooksPath="+(OperatingSystem.IsWindows()?"NUL":"/dev/null"),
                "commit","--quiet","-m","synthetic fixture"]);
            return Git(["rev-parse","HEAD"]);
        }
        public string Git(string[] args)
        {
            var start=new ProcessStartInfo("git"){
                WorkingDirectory=Root,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
            foreach(var key in start.Environment.Keys.Where(x=>x.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)).ToArray())
                start.Environment.Remove(key);
            start.Environment["GIT_CONFIG_NOSYSTEM"]="1";
            start.Environment["GIT_CONFIG_GLOBAL"]=OperatingSystem.IsWindows()?"NUL":"/dev/null";
            start.Environment["GIT_TERMINAL_PROMPT"]="0";
            start.Environment["GIT_ALLOW_PROTOCOL"]="";
            foreach(var arg in args)start.ArgumentList.Add(arg);
            using var process=Process.Start(start)??throw new InvalidOperationException();
            var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(10000)){process.Kill(true);throw new TimeoutException("git fixture timeout");}
            Assert.Equal(0,process.ExitCode);
            return output.GetAwaiter().GetResult().Trim();
        }
        public void Dispose()
        {
            var pending=new Stack<string>();pending.Push(Root);
            while(pending.TryPop(out var dir))
                foreach(var entry in Directory.EnumerateFileSystemEntries(dir))
                {
                    var attributes=File.GetAttributes(entry);
                    if((attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("Unexpected fixture link.");
                    if((attributes&FileAttributes.Directory)!=0)pending.Push(entry);
                    else if((attributes&FileAttributes.ReadOnly)!=0)File.SetAttributes(entry,attributes&~FileAttributes.ReadOnly);
                }
            Directory.Delete(Root,true);
        }
    }

    [Fact]
    public void Exact_pinned_declaration_diff_classifies_numeric_change_without_authority()
    {
        using var f=new Fixture();
        f.Project(("Major","1.2.3"),("Minor","2.9.0"),("Patch","2.1.9"),("Down","10.0.0"),("Remove","1.0.0"),("Same","1.0.0"));
        var baseline=f.Commit();
        f.Project(("Major","2.0.0"),("Minor","2.10.0"),("Patch","2.1.10"),("Down","9.9.9"),("Add","1.0.0"),("Same","1.0.0"));
        var candidate=f.Commit();
        f.Write(Api,"PRIVATE_DIRTY_SENTINEL");
        f.Write("src/RAC.Api/obj/project.assets.json","PRIVATE_ASSETS_SENTINEL");
        var status=f.Git(["status","--porcelain"]);
        var r=MasterDependencyChangeReview.Query(f.Root,baseline,candidate);
        Assert.True(r.ComparisonComplete);
        Assert.Equal("DECLARED_CHANGES_REVIEW_REQUIRED",r.Status);
        Assert.Equal(baseline,r.BaselineCommit);Assert.Equal(candidate,r.CandidateCommit);
        Assert.Equal(baseline,r.RollbackReferenceCommit);
        Assert.Equal(6,r.Changes.Count);
        Assert.All(r.Changes,x=>Assert.Equal(Api,x.Project));
        Assert.Equal(new[]{"Add","Down","Major","Minor","Patch","Remove"},r.Changes.Select(x=>x.PackageId));
        Assert.Equal(("ADDED","NONE"),(r.Changes[0].Kind,r.Changes[0].Magnitude));
        Assert.Equal(("DOWNGRADED","MAJOR"),(r.Changes[1].Kind,r.Changes[1].Magnitude));
        Assert.Equal(("UPGRADED","MAJOR"),(r.Changes[2].Kind,r.Changes[2].Magnitude));
        Assert.Equal(("UPGRADED","MINOR"),(r.Changes[3].Kind,r.Changes[3].Magnitude));
        Assert.Equal(("UPGRADED","PATCH"),(r.Changes[4].Kind,r.Changes[4].Magnitude));
        Assert.Equal(("REMOVED","NONE"),(r.Changes[5].Kind,r.Changes[5].Magnitude));
        Assert.Null(r.Changes[0].BaselineVersion);Assert.Equal("1.0.0",r.Changes[0].CandidateVersion);
        Assert.Equal("1.0.0",r.Changes[5].BaselineVersion);Assert.Null(r.Changes[5].CandidateVersion);
        Assert.False(r.ResolvedGraphVerified);Assert.False(r.LicensesVerified);Assert.False(r.VulnerabilitiesVerified);
        Assert.False(r.CompatibilityVerified);Assert.False(r.RollbackTested);Assert.False(r.InstallationAuthorized);
        Assert.False(r.MergeAuthorized);Assert.False(r.DeploymentAuthorized);Assert.False(r.TradingAuthorized);
        Assert.True(r.HumanReviewRequired);Assert.Matches("^[0-9A-F]{64}$",r.ReviewSha256!);
        var serialized=JsonSerializer.Serialize(r);
        Assert.DoesNotContain("PRIVATE_",serialized);
        Assert.Equal(serialized,JsonSerializer.Serialize(MasterDependencyChangeReview.Query(f.Root,baseline,candidate)));
        Assert.Equal(status,f.Git(["status","--porcelain"]));
    }

    [Fact]
    public void Different_commits_with_same_literal_versions_do_not_claim_identical_build()
    {
        using var f=new Fixture();f.Project(("Fixture.Package","1.0.0"));var baseline=f.Commit();
        f.Write("src/RAC.Domain/fixture.cs","PRIVATE_CODE_SENTINEL");var candidate=f.Commit();
        var r=MasterDependencyChangeReview.Query(f.Root,baseline,candidate);
        Assert.True(r.ComparisonComplete);Assert.Empty(r.Changes);
        Assert.Equal("NO_LITERAL_VERSION_CHANGES",r.Status);
        Assert.False(r.ResolvedGraphVerified);Assert.False(r.CompatibilityVerified);Assert.False(r.MergeAuthorized);
        Assert.Null(r.RollbackReferenceCommit);
    }

    [Theory]
    [InlineData("incomplete")]
    [InlineData("case-alias")]
    [InlineData("solution-change")]
    public void Incomparable_metadata_never_publishes_partial_changes(string scenario)
    {
        using var f=new Fixture();f.Project(("Fixture.Package","1.0.0"));var baseline=f.Commit();
        if(scenario=="incomplete")f.Write(Api,"<Project><Import Project=\"PRIVATE_SECRET_SENTINEL\"/></Project>");
        else if(scenario=="case-alias")f.Project(("fixture.package","2.0.0"));
        else f.Solution(Known.Where(x=>x!=Domain).ToArray());
        var candidate=f.Commit();
        var r=MasterDependencyChangeReview.Query(f.Root,baseline,candidate);
        Assert.False(r.ComparisonComplete);Assert.Equal("INCOMPARABLE_DECLARATIONS",r.Status);
        Assert.Empty(r.Changes);Assert.Null(r.ReviewSha256);Assert.Null(r.RollbackReferenceCommit);
        Assert.DoesNotContain("PRIVATE_SECRET_SENTINEL",JsonSerializer.Serialize(r));
    }

    [Fact]
    public void Commit_references_must_be_exact_and_distinct()
    {
        using var f=new Fixture();var baseline=f.Commit();
        Assert.Throws<ArgumentException>(()=>MasterDependencyChangeReview.Query(f.Root,"HEAD",baseline));
        Assert.Throws<ArgumentException>(()=>MasterDependencyChangeReview.Query(f.Root,baseline,baseline));
        Assert.Throws<ArgumentException>(()=>MasterDependencyChangeReview.Query(f.Root,baseline,baseline[..8]));
    }
}
