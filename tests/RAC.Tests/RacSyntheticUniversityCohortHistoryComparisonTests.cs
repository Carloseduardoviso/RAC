using System.Text.Json;
using RAC.Application;
using Cohort=RAC.Application.RacSyntheticUniversityCohortReview;
using Archive=RAC.Application.RacSyntheticUniversityCohortArchive;
using Comparison=RAC.Application.RacSyntheticUniversityCohortHistoryComparison;

namespace RAC.Tests;

public sealed class RacSyntheticUniversityCohortHistoryComparisonTests : IDisposable
{
    private readonly string directory=Directory.CreateTempSubdirectory("rac-university-history-compare-").FullName;
    private static readonly DateTimeOffset Cutoff=new(2026,12,30,12,0,0,TimeSpan.Zero);
    private RacSyntheticUniversityCohortArchiveStore Store()=>new(directory);

    private static Cohort.Member Member(string id,string role,int? days=null,bool passed=true)
    {
        var plan=RacOrganizationTrainingPolicy.Create(id,role);
        var observations=days.HasValue&&plan.RequiredModules.Count>0
            ? new[]{new RacOrganizationTrainingPolicy.Observation(plan.RequiredModules[0],new string('A',64),
                passed,Cutoff.AddDays(-days.Value),plan.PlanId)}
            : Array.Empty<RacOrganizationTrainingPolicy.Observation>();
        return new(id,role,observations);
    }

    private string Save(DateTimeOffset cutoff,params Cohort.Member[] members)
    {
        using var stream=new MemoryStream();
        Archive.ExportJson(stream,cutoff,members);
        stream.Position=0;
        return Store().Save(stream);
    }

    public void Dispose()=>Directory.Delete(directory,recursive:true);

    [Fact]
    public void Selects_exact_ids_at_same_cutoff_and_discloses_all_alternatives_without_electing_one()
    {
        var a=Save(Cutoff,Member("demo-a","MARKET_DISCOVERY"));
        var b=Save(Cutoff,Member("demo-b","CAPITAL_ANALYSIS",1,false));
        var c=Save(Cutoff,Member("demo-c","UNDECLARED_ROLE"));
        var result=Comparison.Compare(Store(),a,Cutoff,b,Cutoff);
        Assert.Equal(a,result.Base.ArchiveSha256);
        Assert.Equal(b,result.Review.ArchiveSha256);
        Assert.Equal("SAME_CUTOFF",result.CutoffRelation);
        Assert.False(result.SameDocument);
        Assert.True(result.Base.Conflict);
        Assert.True(result.Review.Conflict);
        Assert.Equal(new[]{a,b,c}.Order(StringComparer.Ordinal),result.Base.VersionIdentities);
        Assert.Equal(result.Base.VersionIdentities.ToArray(),result.Review.VersionIdentities.ToArray());
        Assert.Equal(3,Directory.GetFiles(directory).Length);
    }

    [Fact]
    public void Uses_historical_versions_and_declared_deltas_in_the_explicit_direction()
    {
        var member=Member("demo-a","MARKET_DISCOVERY",89);
        var baseline=Save(Cutoff,member);
        var later=Cutoff.AddDays(2);
        var revised=Save(later,member);
        var result=Comparison.Compare(Store(),baseline,Cutoff,revised,later);
        Assert.Equal("REVIEW_LATER",result.CutoffRelation);
        Assert.False(result.Base.Conflict);
        Assert.False(result.Review.Conflict);
        Assert.Equal(0,result.Delta.MemberCount);
        var shared=Assert.Single(result.Modules,x=>x.ModuleId=="SECURITY_AND_SCOPE");
        Assert.Equal("BOTH",shared.Presence);
        Assert.NotNull(shared.Delta);
        Assert.Equal(-1,shared.Delta.RecentUnverified);
        Assert.Equal(1,shared.Delta.StaleDeclarations);
        var reverse=Comparison.Compare(Store(),revised,later,baseline,Cutoff);
        Assert.Equal("REVIEW_EARLIER",reverse.CutoffRelation);
        var reversed=Assert.Single(reverse.Modules,x=>x.ModuleId=="SECURITY_AND_SCOPE");
        Assert.Equal(1,reversed.Delta!.RecentUnverified);
        Assert.Equal(-1,reversed.Delta.StaleDeclarations);
    }

    [Fact]
    public void Missing_module_has_no_delta_while_shared_zero_is_an_observed_zero()
    {
        var a=Save(Cutoff,Member("demo-a","MARKET_DISCOVERY"));
        var b=Save(Cutoff,Member("demo-b","CAPITAL_ANALYSIS"));
        var result=Comparison.Compare(Store(),a,Cutoff,b,Cutoff);
        var absent=Assert.Single(result.Modules,x=>x.ModuleId=="ADVISORY_ONLY_CAPACITY");
        Assert.Equal("REVIEW_ONLY",absent.Presence);
        Assert.Null(absent.BaseCounts);
        Assert.NotNull(absent.ReviewCounts);
        Assert.Null(absent.Delta);
        var removed=Assert.Single(result.Modules,x=>x.ModuleId=="PUBLIC_DATA_INTEGRITY");
        Assert.Equal("BASE_ONLY",removed.Presence);
        Assert.NotNull(removed.BaseCounts);
        Assert.Null(removed.ReviewCounts);
        Assert.Null(removed.Delta);
        var shared=Assert.Single(result.Modules,x=>x.ModuleId=="SECURITY_AND_SCOPE");
        Assert.Equal(0,shared.BaseCounts!.RecentUnverified);
        Assert.Equal(0,shared.ReviewCounts!.RecentUnverified);
        Assert.Equal(0,shared.Delta!.RecentUnverified);
        Assert.Equal(result.Modules.Select(x=>x.ModuleId).Order(StringComparer.Ordinal),result.Modules.Select(x=>x.ModuleId));
    }

    [Fact]
    public void Comparing_same_document_retains_other_versions_and_zero_deltas()
    {
        var a=Save(Cutoff,Member("demo-a","CAPITAL_ANALYSIS"));
        _=Save(Cutoff,Member("demo-b","UNDECLARED_ROLE"));
        var result=Comparison.Compare(Store(),a,Cutoff,a,Cutoff);
        Assert.True(result.SameDocument);
        Assert.True(result.Base.Conflict);
        Assert.True(result.Review.Conflict);
        Assert.Equal(2,result.Base.VersionIdentities.Count);
        Assert.All(result.Modules,x=>
        {
            Assert.Equal("BOTH",x.Presence);
            Assert.Equal(0,x.Delta!.RequiredMembers);
            Assert.Equal(0,x.Delta.NoDeclarations);
        });
        Assert.False(result.PracticeVerified);
        Assert.False(result.CertificationAuthorized);
        Assert.False(result.IndependentReviewVerified);
    }

    [Fact]
    public void Requires_both_exact_identities_and_cutoffs_without_fallback_or_mutation()
    {
        var a=Save(Cutoff,Member("demo-a","MARKET_DISCOVERY"));
        Assert.Throws<FileNotFoundException>(()=>Comparison.Compare(Store(),a,Cutoff,new string('F',64),Cutoff));
        Assert.Throws<ArgumentException>(()=>Comparison.Compare(Store(),a,Cutoff,a,Cutoff.AddSeconds(1)));
        Assert.Throws<ArgumentException>(()=>Comparison.Compare(Store(),"demo-missing",Cutoff,a,Cutoff));
        Assert.Throws<ArgumentException>(()=>Comparison.Compare(Store(),a,default,a,Cutoff));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public void Json_export_is_deterministic_and_never_modifies_archived_report_bytes()
    {
        var a=Save(Cutoff,Member("demo-a","MARKET_DISCOVERY"));
        var b=Save(Cutoff,Member("demo-b","CAPITAL_ANALYSIS"));
        var files=Directory.GetFiles(directory).ToDictionary(x=>x,File.ReadAllBytes);
        byte[] Export()
        {
            using var output=new MemoryStream();
            Comparison.ExportJson(output,Store(),a,Cutoff,b,Cutoff);
            return output.ToArray();
        }
        var bytes=Export();
        Assert.Equal(bytes,Export());
        using var doc=JsonDocument.Parse(bytes);
        var root=doc.RootElement;
        Assert.Equal(1,root.GetProperty("schemaVersion").GetInt32());
        var report=root.GetProperty("report");
        Assert.Equal("SYNTHETIC_ONLY",report.GetProperty("scope").GetString());
        Assert.False(report.GetProperty("practiceVerified").GetBoolean());
        Assert.False(report.GetProperty("certificationAuthorized").GetBoolean());
        Assert.False(report.GetProperty("activationAuthorized").GetBoolean());
        Assert.False(report.GetProperty("tradingAuthorized").GetBoolean());
        Assert.Equal(files.Count,Directory.GetFiles(directory).Length);
        foreach(var file in files)Assert.Equal(file.Value,File.ReadAllBytes(file.Key));
    }

    [Fact]
    public void Versioned_cli_browser_fixture_reproduces_direct_comparison_bytes()
    {
        DirectoryInfo? root=new(AppContext.BaseDirectory);
        while(root is not null&&!File.Exists(Path.Combine(root.FullName,"docs","fixtures","university-cohort-demo-v1.json")))
            root=root.Parent;
        Assert.NotNull(root);
        var folder=Path.Combine(root.FullName,"docs","fixtures");
        using var baseline=File.OpenRead(Path.Combine(folder,"university-cohort-demo-v1.json"));
        using var review=File.OpenRead(Path.Combine(folder,"university-cohort-review-v1.json"));
        var a=Store().Save(baseline);var b=Store().Save(review);
        using var output=new MemoryStream();
        Comparison.ExportJson(output,Store(),a,Cutoff,b,Cutoff);
        Assert.Equal(File.ReadAllBytes(Path.Combine(folder,"university-cohort-history-comparison-v1.json")),output.ToArray());
    }
}