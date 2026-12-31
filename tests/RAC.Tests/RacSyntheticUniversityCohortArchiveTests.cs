using System.Security.Cryptography;
using System.Text;
using RAC.Application;
using Review=RAC.Application.RacSyntheticUniversityCohortReview;
using Archive=RAC.Application.RacSyntheticUniversityCohortArchive;

namespace RAC.Tests;

public sealed class RacSyntheticUniversityCohortArchiveTests : IDisposable
{
    private readonly string directory=Directory.CreateTempSubdirectory("rac-university-cohort-archive-").FullName;
    private static readonly DateTimeOffset Cutoff=new(2026,12,30,12,0,0,TimeSpan.Zero);
    private static Review.Member Member(string id,string role,int? days=null,bool passed=true)
    {
        var plan=RacOrganizationTrainingPolicy.Create(id,role);
        var observations=days.HasValue&&plan.RequiredModules.Count>0
            ? new[]{new RacOrganizationTrainingPolicy.Observation(plan.RequiredModules[0],new string('A',64),passed,
                Cutoff.AddDays(-days.Value),plan.PlanId)}
            : Array.Empty<RacOrganizationTrainingPolicy.Observation>();
        return new(id,role,observations);
    }

    private static byte[] Export(DateTimeOffset cutoff,params Review.Member[] cohort)
    {
        using var output=new MemoryStream();
        Archive.ExportJson(output,cutoff,cohort);
        return output.ToArray();
    }
    private static byte[] Ordinary()=>Export(Cutoff,Member("demo-a","MARKET_DISCOVERY",1));
    private RacSyntheticUniversityCohortArchiveStore Store()=>new(directory);
    private string Save(byte[] bytes)
    {
        using var input=new MemoryStream(bytes);return Store().Save(input);
    }
    public void Dispose()=>Directory.Delete(directory,recursive:true);

    [Fact]
    public void Canonical_export_round_trip_retains_aggregate_and_exact_bytes()
    {
        var bytes=Ordinary();
        var identity=Save(bytes);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)),identity);
        var snapshot=Store().Query(identity,Cutoff);
        Assert.Equal(identity,snapshot.ArchiveSha256);
        Assert.Equal(Cutoff,snapshot.AsOf);
        Assert.Equal(1,snapshot.Report.MemberCount);
        Assert.False(snapshot.Report.PracticeVerified);
        Assert.False(snapshot.Report.CertificationAuthorized);
        Assert.Equal(bytes,File.ReadAllBytes(Assert.Single(Directory.GetFiles(directory))));
        Assert.DoesNotContain("demo-a",Encoding.UTF8.GetString(bytes),StringComparison.Ordinal);
    }

    [Fact]
    public void Different_versions_at_same_cutoff_coexist_and_are_never_preferred_implicitly()
    {
        var a=Save(Ordinary());
        var b=Save(Export(Cutoff,Member("demo-b","CAPITAL_ANALYSIS",1,false)));
        Assert.NotEqual(a,b);
        var result=Store().QueryAtCutoff(Cutoff);
        Assert.Equal("MULTIPLE_DOCUMENT_VERSIONS_AT_CUTOFF",result.Status);
        Assert.True(result.Conflict);
        Assert.Equal(new[]{a,b}.Order(StringComparer.Ordinal),result.Versions.Select(x=>x.ArchiveSha256));
        Assert.Equal(2,Directory.GetFiles(directory).Length);
        Assert.Equal("REVIEW_AND_RETRAINING_RECOMMENDED",Store().Query(b,Cutoff).Report.Status);
    }

    [Fact]
    public void Future_cutoff_does_not_replace_historical_snapshot_and_missing_cutoff_is_empty()
    {
        var member=Member("demo-a","MARKET_DISCOVERY",89);
        var old=Save(Export(Cutoff,member));
        var future=Cutoff.AddDays(2);
        var later=Save(Export(future,member));
        Assert.NotEqual(old,later);
        Assert.Equal("SINGLE_REPORT_AT_CUTOFF",Store().QueryAtCutoff(Cutoff).Status);
        Assert.Equal(1,Store().Query(old,Cutoff).Report.Modules.Sum(x=>x.RecentUnverified));
        Assert.Equal(1,Store().Query(later,future).Report.Modules.Sum(x=>x.StaleDeclarations));
        var absent=Store().QueryAtCutoff(Cutoff.AddDays(-1));
        Assert.Equal("NO_REPORT_AT_CUTOFF",absent.Status);
        Assert.Empty(absent.Versions);
    }

    [Fact]
    public void Unknown_curriculum_module_absence_differs_from_known_zero_declarations()
    {
        var known=Save(Export(Cutoff,Member("demo-a","MARKET_DISCOVERY")));
        var unknown=Save(Export(Cutoff,Member("demo-b","UNDECLARED_ROLE")));
        var a=Store().Query(known,Cutoff).Report;
        var b=Store().Query(unknown,Cutoff).Report;
        Assert.All(a.Modules,x=>
        {
            Assert.Equal(0,x.RecentUnverified);
            Assert.Equal(1,x.NoDeclarations);
        });
        Assert.Empty(b.Modules);
        Assert.Equal(1,b.UnknownCurriculumMembers);
        Assert.NotEqual(known,unknown);
    }

    [Fact]
    public void Equivalent_export_reordering_and_legacy_line_endings_converge()
    {
        var a=Member("demo-a","MARKET_DISCOVERY");
        var b=Member("demo-b","CAPITAL_ANALYSIS");
        var bytes=Export(Cutoff,a,b);
        Assert.Equal(bytes,Export(Cutoff,b,a));
        var legacy=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\n","\r\n",StringComparison.Ordinal)+"\r\n");
        var ids=new string[2];
        Parallel.Invoke(()=>ids[0]=Save(bytes),()=>ids[1]=Save(legacy));
        Assert.Equal(ids[0],ids[1]);
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public void Invalid_fixture_is_not_saved_or_allowed_to_replace_an_existing_version()
    {
        var bytes=Ordinary();var id=Save(bytes);
        var file=Assert.Single(Directory.GetFiles(directory));
        Assert.Throws<InvalidDataException>(()=>Save(bytes[..^1]));
        var json=Encoding.UTF8.GetString(bytes);
        Assert.Throws<InvalidDataException>(()=>Save(Encoding.UTF8.GetBytes(json.Replace("\"memberCount\": 1","\"memberCount\": 2",StringComparison.Ordinal))));
        Assert.Throws<InvalidDataException>(()=>Save(Encoding.UTF8.GetBytes(json.Replace("\"practiceVerified\": false","\"practiceVerified\": true",StringComparison.Ordinal))));
        Assert.Throws<ArgumentException>(()=>Store().Query(id,Cutoff.AddSeconds(1)));
        Assert.Throws<FileNotFoundException>(()=>Store().Query(new string('F',64),Cutoff));
        Assert.Equal(bytes,File.ReadAllBytes(file));
        File.WriteAllBytes(file,bytes[..^1]);
        Assert.Throws<InvalidDataException>(()=>Save(bytes));
        Assert.Equal(bytes[..^1],File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(directory));
    }
}