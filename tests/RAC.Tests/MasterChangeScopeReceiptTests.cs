using System.Diagnostics;
using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterChangeScopeReceiptTests
{
    private const string A="tools/RAC.MasterCli/ScopeFixture.cs";
    private const string B="tests/RAC.Tests/MasterScopeFixtureTests.cs";
    private const string C="docs/ETAPA-34-INVENTARIO-TECNICO.md";

    private sealed class Fixture:IDisposable
    {
        public string Root{get;}=Path.Combine(Path.GetTempPath(),"rac-commit-scope-"+Guid.NewGuid().ToString("N"));
        public Fixture()
        {
            Directory.CreateDirectory(Root);
            Git(["init","--quiet","--object-format=sha1"]);
            Git(["config","core.ignorecase","false"]);
        }
        public void Write(string relative,string text)
        {
            var path=Path.Combine(Root,relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path,text);
        }
        public string CommitAll(){Git(["add","--all"]);return CommitIndex();}
        public string CommitIndex()
        {
            Git(["-c","user.name=Fixture","-c","user.email=fixture@example.invalid","-c","commit.gpgsign=false",
                "-c","core.hooksPath="+(OperatingSystem.IsWindows()?"NUL":"/dev/null"),"commit","--quiet","-m","synthetic scope fixture"]);
            return Git(["rev-parse","HEAD"]);
        }
        public string MergeObject(string tree,string first,string second)=>Git(["-c","user.name=Fixture",
            "-c","user.email=fixture@example.invalid","-c","commit.gpgsign=false","commit-tree",tree,"-p",first,"-p",second,"-m","synthetic merge"]);
        public string Blob(string text)=>Git(["hash-object","-w","--stdin"],text);
        public void Index(string mode,string blob,string path)=>Git(["update-index","--add","--cacheinfo",mode+","+blob+","+path]);
        public string Git(string[] args,string? stdin=null)
        {
            var start=new ProcessStartInfo("git"){
                WorkingDirectory=Root,UseShellExecute=false,RedirectStandardInput=stdin is not null,
                RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
            foreach(var key in start.Environment.Keys.Where(x=>x.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)).ToArray())
                start.Environment.Remove(key);
            start.Environment["GIT_CONFIG_NOSYSTEM"]="1";
            start.Environment["GIT_CONFIG_GLOBAL"]=OperatingSystem.IsWindows()?"NUL":"/dev/null";
            start.Environment["GIT_TERMINAL_PROMPT"]="0";start.Environment["GIT_ALLOW_PROTOCOL"]="";
            foreach(var arg in args)start.ArgumentList.Add(arg);
            using var process=Process.Start(start)??throw new InvalidOperationException();
            if(stdin is not null){process.StandardInput.Write(stdin);process.StandardInput.Close();}
            var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(10000)){process.Kill(true);throw new TimeoutException("git fixture timeout");}
            Assert.Equal(0,process.ExitCode);return output.GetAwaiter().GetResult().Trim();
        }
        public void Dispose()
        {
            var pending=new Stack<string>();pending.Push(Root);
            while(pending.TryPop(out var dir))
                foreach(var entry in Directory.EnumerateFileSystemEntries(dir))
                {
                    var attrs=File.GetAttributes(entry);
                    if((attrs&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("Unexpected fixture link");
                    if((attrs&FileAttributes.Directory)!=0)pending.Push(entry);
                    else if((attrs&FileAttributes.ReadOnly)!=0)File.SetAttributes(entry,attrs&~FileAttributes.ReadOnly);
                }
            Directory.Delete(Root,true);
        }
    }

    private static void Refused(MasterChangeScopeReceipt.Report report,string status)
    {
        Assert.Equal(status,report.Status);Assert.False(report.ScopeMatches);
        Assert.Empty(report.Changes);Assert.Equal(0,report.ChangedCount);
        Assert.Null(report.DeltaSha256);Assert.Null(report.RollbackReference);
        Assert.False(report.WorkingTreeIsolationVerified);Assert.False(report.HumanApprovalVerified);
        Assert.False(report.CiQualityVerified);Assert.False(report.RollbackRehearsed);
        Assert.False(report.DeploymentAuthorized);Assert.False(report.TradingAuthorized);
        Assert.DoesNotContain("PRIVATE_",JsonSerializer.Serialize(report),StringComparison.Ordinal);
    }

    [Fact]
    public void Exact_declared_delta_binds_only_immutable_blobs_and_one_direct_parent()
    {
        using var f=new Fixture();
        f.Write(A,"PRIVATE_BEFORE");f.Write(C,"unchanged document");
        var baseline=f.CommitAll();var before=f.Git(["rev-parse",baseline+":"+A]);
        f.Write(A,"PRIVATE_AFTER");f.Write(B,"PRIVATE_TEST");var candidate=f.CommitAll();
        var after=f.Git(["rev-parse",candidate+":"+A]);var added=f.Git(["rev-parse",candidate+":"+B]);
        // Deliberately dirty checkout after candidate commit. Metadata query
        // must use pinned tree objects, never working content.
        f.Write(A,"PRIVATE_DIRTY");f.Write("private-untracked.txt","PRIVATE_UNTRACKED");
        var state=f.Git(["status","--porcelain"]);var head=f.Git(["rev-parse","HEAD"]);
        var r=MasterChangeScopeReceipt.Query(f.Root,baseline,candidate,[B,A]);
        Assert.Equal("LOCAL_GIT_SCOPE_MATCH",r.Status);Assert.True(r.BaseCommitVerified);Assert.True(r.CandidateCommitVerified);
        Assert.True(r.DirectSingleParentVerified);Assert.True(r.ScopeMatches);Assert.Equal(2,r.ChangedCount);
        Assert.Equal(baseline,r.RollbackReference);Assert.Equal(baseline,r.BaseCommit);Assert.Equal(candidate,r.CandidateCommit);
        var modified=Assert.Single(r.Changes,x=>x.Path==A);
        Assert.Equal("MODIFIED",modified.Kind);Assert.Equal(before,modified.BeforeBlob);Assert.Equal(after,modified.AfterBlob);
        var addition=Assert.Single(r.Changes,x=>x.Path==B);
        Assert.Equal("ADDED",addition.Kind);Assert.Null(addition.BeforeBlob);Assert.Equal(added,addition.AfterBlob);
        Assert.Matches("^[A-F0-9]{64}$",r.DeltaSha256!);
        Assert.False(r.WorkingTreeIsolationVerified);Assert.False(r.HumanApprovalVerified);
        Assert.False(r.CiQualityVerified);Assert.False(r.RollbackRehearsed);
        Assert.False(r.DeploymentAuthorized);Assert.False(r.TradingAuthorized);
        var json=JsonSerializer.Serialize(r);Assert.DoesNotContain("PRIVATE_",json);Assert.DoesNotContain(f.Root,json);
        Assert.Equal(json,JsonSerializer.Serialize(MasterChangeScopeReceipt.Command(f.Root,["recibo-escopo-git","--base",baseline,"--candidate",candidate,"--path",A,"--path",B])));
        Assert.Equal(state,f.Git(["status","--porcelain"]));Assert.Equal(head,f.Git(["rev-parse","HEAD"]));
    }

    [Fact]
    public void Undeclared_extra_or_unchanged_expected_path_refuses_without_disclosing_names()
    {
        using var f=new Fixture();f.Write(A,"before");f.Write(C,"unchanged");
        var baseline=f.CommitAll();f.Write(A,"after");var candidate=f.CommitAll();
        Refused(MasterChangeScopeReceipt.Query(f.Root,baseline,candidate,[A,C]),"GIT_SCOPE_MISMATCH");
        f.Write(A,"later");f.Write("src/RAC.Api/PRIVATE_SENTINEL.cs","PRIVATE_SOURCE");
        var outside=f.CommitAll();
        Refused(MasterChangeScopeReceipt.Query(f.Root,candidate,outside,[A]),"GIT_SCOPE_MISMATCH");
    }

    [Fact]
    public void Selectors_are_literal_bounded_exact_case_and_cannot_expand_scope()
    {
        using var f=new Fixture();f.Write(A,"before");var baseline=f.CommitAll();
        f.Write(A,"after");var candidate=f.CommitAll();
        foreach(var paths in new string[][]{
            [],[A,A],[A,"tools/RAC.MasterCli/scopefixture.cs"],
            ["tools/rac.mastercli/ScopeFixture.cs"],["tools/RAC.MasterCli/../PRIVATE_SENTINEL.cs"],
            ["tools/RAC.MasterCli/PRIVATE\\SENTINEL.cs"],["tools/RAC.MasterCli/*.cs"],
            ["C:/PRIVATE_SENTINEL.cs"],["src/RAC.Api/PRIVATE_SENTINEL.cs"],
            ["tools/RAC.MasterCli/ScopeFixture.exe"],["tests/RAC.Tests/OtherFixture.cs"],
            Enumerable.Range(0,65).Select(i=>$"tools/RAC.MasterCli/Cap{i}.cs").ToArray()})
        {
            var error=Assert.Throws<ArgumentException>(()=>MasterChangeScopeReceipt.Query(f.Root,baseline,candidate,paths));
            Assert.DoesNotContain("PRIVATE_",error.Message);
        }
        Assert.Throws<ArgumentException>(()=>MasterChangeScopeReceipt.Command(f.Root,["recibo-escopo-git","--candidate",candidate,"--base",baseline,"--path",A]));
        Assert.Throws<ArgumentException>(()=>MasterChangeScopeReceipt.Query(f.Root,"HEAD",candidate,[A]));
        Assert.Throws<ArgumentException>(()=>MasterChangeScopeReceipt.Query(f.Root,baseline,candidate.ToUpperInvariant(),[A]));
    }

    [Fact]
    public void Nonparent_merge_and_same_commit_are_not_a_supervised_single_change()
    {
        using var f=new Fixture();f.Write(A,"first");var baseline=f.CommitAll();
        f.Write(A,"second");var middle=f.CommitAll();
        f.Write(A,"third");var candidate=f.CommitAll();
        Refused(MasterChangeScopeReceipt.Query(f.Root,baseline,candidate,[A]),"GIT_PARENT_MISMATCH");
        Refused(MasterChangeScopeReceipt.Query(f.Root,candidate,candidate,[A]),"GIT_PARENT_MISMATCH");
        var tree=f.Git(["rev-parse",candidate+"^{tree}"]);
        var merge=f.MergeObject(tree,middle,baseline);
        Refused(MasterChangeScopeReceipt.Query(f.Root,middle,merge,[A]),"GIT_PARENT_MISMATCH");
    }

    [Theory]
    [InlineData("120000")]
    [InlineData("100755")]
    [InlineData("160000")]
    public void Executable_symlink_and_gitlink_are_rejected_even_when_declared(string mode)
    {
        using var f=new Fixture();f.Write(A,"before");var baseline=f.CommitAll();
        var blob=mode=="160000"?baseline:f.Blob("PRIVATE_LINK_OR_MODE");
        f.Index(mode,blob,A);var candidate=f.CommitIndex();
        Refused(MasterChangeScopeReceipt.Query(f.Root,baseline,candidate,[A]),"GIT_UNSUPPORTED_CHANGE");
    }

    [Fact]
    public void Deletion_is_not_an_allowed_supervised_delta()
    {
        using var f=new Fixture();f.Write(A,"before");var baseline=f.CommitAll();
        f.Git(["rm","--cached","--quiet","--",A]);var candidate=f.CommitIndex();
        Refused(MasterChangeScopeReceipt.Query(f.Root,baseline,candidate,[A]),"GIT_UNSUPPORTED_CHANGE");
    }

    [Fact]
    public void Tree_aliases_including_ancestor_case_aliases_refuse_before_publishing()
    {
        using var f=new Fixture();f.Write(A,"before");var baseline=f.CommitAll();
        f.Write(A,"after");f.Git(["add","--",A]);
        var blob=f.Blob("PRIVATE_CASE");
        f.Index("100644",blob,"tools/rac.mastercli/PRIVATE_SENTINEL.cs");
        var candidate=f.CommitIndex();
        var tree=f.Git(["ls-tree","-r","--name-only",candidate]);
        Assert.Contains(A,tree);Assert.Contains("tools/rac.mastercli/PRIVATE_SENTINEL.cs",tree);
        Refused(MasterChangeScopeReceipt.Query(f.Root,baseline,candidate,[A]),"GIT_TREE_UNAVAILABLE");
    }

    [Fact]
    public void Unbounded_tree_inventory_is_refused_without_partial_scope_receipt()
    {
        using var f=new Fixture();f.Write(A,"before");var baseline=f.CommitAll();
        var blob=f.Blob("PRIVATE_CAP");
        var rows=string.Concat(Enumerable.Range(0,4096).Select(i=>$"100644 {blob}\ttools/RAC.MasterCli/Cap{i:D4}.cs\n"));
        f.Git(["update-index","--index-info"],rows);
        var candidate=f.CommitIndex();
        Refused(MasterChangeScopeReceipt.Query(f.Root,baseline,candidate,[A]),"GIT_TREE_UNAVAILABLE");
    }

    [Fact]
    public void Empty_git_tree_object_is_not_invisible_to_exact_scope_receipt()
    {
        using var f=new Fixture();f.Write(A,"before");var baseline=f.CommitAll();
        f.Write(A,"after");var normal=f.CommitAll();
        var empty=f.Git(["mktree"],"");
        var rows=f.Git(["ls-tree",normal+"^{tree}"]);
        var newTree=f.Git(["mktree"],rows+"\n040000 tree "+empty+"\tPRIVATE_EMPTY_DIR\n");
        var candidate=f.Git(["-c","user.name=Fixture","-c","user.email=fixture@example.invalid",
            "-c","commit.gpgsign=false","commit-tree",newTree,"-p",baseline,"-m","synthetic empty tree"]);
        Assert.DoesNotContain("PRIVATE_EMPTY_DIR",f.Git(["ls-tree","-r","--name-only",candidate]));
        Assert.Contains("PRIVATE_EMPTY_DIR",f.Git(["ls-tree","-r","-t","--name-only",candidate]));
        Refused(MasterChangeScopeReceipt.Query(f.Root,baseline,candidate,[A]),"GIT_TREE_UNAVAILABLE");
    }

}
