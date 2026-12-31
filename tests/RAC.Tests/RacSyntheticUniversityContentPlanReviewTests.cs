using System.Text;
using System.Text.Json;
using RAC.Application;
using Archive=RAC.Application.RacSyntheticUniversityCohortArchive;
using Cohort=RAC.Application.RacSyntheticUniversityCohortReview;
using Review=RAC.Application.RacSyntheticUniversityContentPlanReview;

namespace RAC.Tests;

public sealed class RacSyntheticUniversityContentPlanReviewTests : IDisposable
{
    private readonly string directory=Directory.CreateTempSubdirectory("rac-university-content-review-").FullName;
    private static readonly DateTimeOffset Cutoff=new(2026,12,30,12,0,0,TimeSpan.Zero);
    private RacSyntheticUniversityCohortArchiveStore Store()=>new(directory);
    private string Save(params string[] fixtureTemplates)
    {
        using var export=new MemoryStream();
        Archive.ExportJson(export,Cutoff,fixtureTemplates.Select((template,index)=>
            new Cohort.Member("demo-fixture-"+index,template,[])).ToArray());
        export.Position=0;
        return Store().Save(export);
    }
    private static Review.Declaration Row(string id,string module,int? required=null,int? covered=null)
        =>new(id,module,required,covered);

    public void Dispose()=>Directory.Delete(directory,recursive:true);

    [Fact]
    public void Uses_the_selected_content_catalogue_order_and_preserves_the_union_without_suggestion()
    {
        var id=Save("CAPITAL_ANALYSIS");
        var result=Review.Compare(Store(),id,Cutoff,"MARKET_DISCOVERY",
            [Row("demo-row-b","OPTIONAL_TOPIC",2),Row("demo-row-a","SECURITY_AND_SCOPE",1,1)]);
        var catalogue=RacOrganizationTrainingPolicy.DescribeSpecialistModules("MARKET_DISCOVERY");
        Assert.Equal(catalogue,result.Modules.Take(catalogue.Count).Select(x=>x.ModuleId).ToArray());
        Assert.Equal(Enumerable.Range(1,catalogue.Count).Select(x=>(int?)x),
            result.Modules.Take(catalogue.Count).Select(x=>x.CatalogPosition));
        var remaining=result.Modules.Skip(catalogue.Count).ToArray();
        Assert.Equal(new[]{"ADVISORY_ONLY_CAPACITY","LEDGER_RECONCILIATION","OPTIONAL_TOPIC"},
            remaining.Select(x=>x.ModuleId));
        Assert.All(remaining,x=>Assert.Null(x.CatalogPosition));
        Assert.Equal(2,Assert.Single(result.Modules,x=>x.ModuleId=="SECURITY_AND_SCOPE").Declarations[0].DocumentOrder);
        Assert.Equal(1,Assert.Single(result.Modules,x=>x.ModuleId=="OPTIONAL_TOPIC").Declarations[0].DocumentOrder);
        Assert.Equal("MARKET_DISCOVERY",result.CatalogTemplate);
        Assert.Equal(id,result.ArchiveSha256);
    }

    [Fact]
    public void Declared_zero_is_comparable_but_unknown_or_unarchived_is_not_zero()
    {
        var id=Save("CAPITAL_ANALYSIS");
        var result=Review.Compare(Store(),id,Cutoff,"MARKET_DISCOVERY",
            [Row("demo-zero","SECURITY_AND_SCOPE",0,0),Row("demo-null","RISK_AND_EMERGENCY_STOP"),
             Row("demo-absent","PUBLIC_DATA_INTEGRITY",0,0)]);
        var zero=Assert.Single(result.Modules,x=>x.ModuleId=="SECURITY_AND_SCOPE");
        Assert.Equal(1,zero.ArchivedRequiredMembers);
        Assert.Equal(0,zero.Declarations[0].DeclaredRequiredMembers);
        Assert.Equal(1,zero.Declarations[0].RequiredMembersDelta);
        Assert.Equal(1,zero.Declarations[0].CatalogCoveredMembersDelta);
        var unknown=Assert.Single(result.Modules,x=>x.ModuleId=="RISK_AND_EMERGENCY_STOP");
        Assert.Null(unknown.Declarations[0].DeclaredRequiredMembers);
        Assert.Null(unknown.Declarations[0].RequiredMembersDelta);
        var absent=Assert.Single(result.Modules,x=>x.ModuleId=="PUBLIC_DATA_INTEGRITY");
        Assert.Null(absent.ArchivedRequiredMembers);
        Assert.Null(absent.Declarations[0].RequiredMembersDelta);
        Assert.Empty(Assert.Single(result.Modules,x=>x.ModuleId=="COVERAGE_AND_STALENESS").Declarations);
    }

    [Fact]
    public void Conflicting_numeric_declarations_remain_separate_in_document_order()
    {
        var id=Save("CAPITAL_ANALYSIS");
        var result=Review.Compare(Store(),id,Cutoff,"CAPITAL_ANALYSIS",[
            Row("demo-z","SECURITY_AND_SCOPE",0,0),Row("demo-other","LEDGER_RECONCILIATION",1,1),
            Row("demo-a","SECURITY_AND_SCOPE",1,1),Row("demo-null","SECURITY_AND_SCOPE")]);
        var module=Assert.Single(result.Modules,x=>x.ModuleId=="SECURITY_AND_SCOPE");
        Assert.True(module.Conflict);
        Assert.True(module.ConflictingRequiredCounts);
        Assert.True(module.ConflictingCoveredCounts);
        Assert.Equal(new[]{"demo-z","demo-a","demo-null"},module.Declarations.Select(x=>x.DeclarationId));
        Assert.Equal(new[]{1,3,4},module.Declarations.Select(x=>x.DocumentOrder));
        Assert.Equal(new int?[]{1,0,null},module.Declarations.Select(x=>x.RequiredMembersDelta).ToArray());
        Assert.False(Assert.Single(result.Modules,x=>x.ModuleId=="LEDGER_RECONCILIATION").Conflict);
    }

    [Fact]
    public void Exact_archive_selection_retains_alternatives_and_unknown_curriculum_does_not_invent_counts()
    {
        var unknown=Save("UNDECLARED_ROLE");
        var alternative=Save("CAPITAL_ANALYSIS");
        var result=Review.Compare(Store(),unknown,Cutoff,"MARKET_DISCOVERY",[Row("demo-zero","SECURITY_AND_SCOPE",0,0)]);
        Assert.Equal(unknown,result.ArchiveSha256);
        Assert.True(result.ArchiveConflict);
        Assert.Equal(new[]{unknown,alternative}.Order(StringComparer.Ordinal),result.ArchiveVersionIdentities);
        Assert.All(result.Modules,x=>Assert.Null(x.ArchivedRequiredMembers));
        var declared=Assert.Single(result.Modules,x=>x.ModuleId=="SECURITY_AND_SCOPE");
        Assert.Equal(0,declared.Declarations[0].DeclaredRequiredMembers);
        Assert.Null(declared.Declarations[0].RequiredMembersDelta);
        Assert.False(result.PracticeVerified);
        Assert.False(result.CertificationAuthorized);
        Assert.False(result.CareerAuthorized);
        Assert.False(result.ActivationAuthorized);
    }

    [Fact]
    public void Rejects_invalid_documentary_scope_duplicate_rows_and_inconsistent_counts()
    {
        var id=Save("CAPITAL_ANALYSIS");
        var valid=Row("demo-ok","SECURITY_AND_SCOPE",1,1);
        void Check(params Review.Declaration[] rows)=>
            Assert.Throws<ArgumentException>(()=>Review.Compare(Store(),id,Cutoff,"CAPITAL_ANALYSIS",rows));
        Check(valid,valid);
        Check(valid with{DeclarationId="person-name"});
        Check(valid with{ModuleId="invalid module"});
        Check(valid with{DeclaredRequiredMembers=-1});
        Check(valid with{DeclaredRequiredMembers=33});
        Check(valid with{DeclaredCatalogCoveredMembers=2});
        Assert.Throws<ArgumentException>(()=>Review.Compare(Store(),id,Cutoff,"UNKNOWN_TEMPLATE",[valid]));
        Assert.Throws<ArgumentException>(()=>Review.Compare(Store(),id,Cutoff.AddSeconds(1),"CAPITAL_ANALYSIS",[valid]));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public void Reads_explicit_fixture_json_and_exports_document_without_mutating_archive()
    {
        var id=Save("CAPITAL_ANALYSIS");
        var originalPath=Assert.Single(Directory.GetFiles(directory));
        var original=File.ReadAllBytes(originalPath);
        const string input="""{"schemaVersion":1,"scope":"SYNTHETIC_ONLY","declarations":[{"declarationId":"demo-row-a","moduleId":"SECURITY_AND_SCOPE","declaredRequiredMembers":0,"declaredCatalogCoveredMembers":null}]}""";
        static IReadOnlyList<Review.Declaration> Read(string value)
        {
            using var stream=new MemoryStream(Encoding.UTF8.GetBytes(value));
            return Review.ReadDeclarations(stream);
        }
        var rows=Read(input);
        var parsed=Assert.Single(rows);
        Assert.Equal(0,parsed.DeclaredRequiredMembers);Assert.Null(parsed.DeclaredCatalogCoveredMembers);
        Assert.Throws<InvalidDataException>(()=>Read(input.Replace("\"declaredCatalogCoveredMembers\":null","\"subjectId\":\"demo-a\"")));
        Assert.Throws<InvalidDataException>(()=>Read(input.Replace("\"scope\":\"SYNTHETIC_ONLY\"","\"scope\":\"LIVE\"")));
        using var output=new MemoryStream();
        Review.ExportJson(output,Store(),id,Cutoff,"CAPITAL_ANALYSIS",rows);
        using var document=JsonDocument.Parse(output.ToArray());
        var result=document.RootElement.GetProperty("report");
        Assert.Equal("SYNTHETIC_ONLY",result.GetProperty("scope").GetString());
        Assert.False(result.GetProperty("practiceVerified").GetBoolean());
        Assert.False(result.GetProperty("certificationAuthorized").GetBoolean());
        Assert.False(result.GetProperty("tradingAuthorized").GetBoolean());
        Assert.Equal(original,File.ReadAllBytes(originalPath));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public void Versioned_cli_browser_fixture_reproduces_direct_content_review_bytes()
    {
        DirectoryInfo? root=new(AppContext.BaseDirectory);
        while(root is not null&&!File.Exists(Path.Combine(root.FullName,"docs","fixtures","university-cohort-demo-v1.json")))
            root=root.Parent;
        Assert.NotNull(root);
        var folder=Path.Combine(root.FullName,"docs","fixtures");
        using var baseline=File.OpenRead(Path.Combine(folder,"university-cohort-demo-v1.json"));
        using var review=File.OpenRead(Path.Combine(folder,"university-cohort-review-v1.json"));
        var store=Store();
        var id=store.Save(baseline);
        store.Save(review);
        using var input=File.OpenRead(Path.Combine(folder,"university-content-plan-review-v1.json"));
        using var output=new MemoryStream();
        Review.ExportJson(output,store,id,Cutoff,"MARKET_DISCOVERY",Review.ReadDeclarations(input));
        Assert.Equal(File.ReadAllBytes(Path.Combine(folder,"university-content-plan-report-v1.json")),output.ToArray());
    }
}