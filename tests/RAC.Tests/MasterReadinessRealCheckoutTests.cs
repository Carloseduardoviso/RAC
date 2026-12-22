using System.Text.Json;
using System.Text.RegularExpressions;
using RAC.MasterCli;

namespace RAC.Tests;

// Full checkout smoke test: use actual producers and committed documentary
// reports, never credentials, DB, external services, or generated report writes.
public sealed class MasterReadinessRealCheckoutTests
{
    private static string CheckoutRoot()
    {
        for(DirectoryInfo? dir=new(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)
            if(File.Exists(Path.Combine(dir.FullName,"docs","RAC-MASTER-INVENTARIO.md"))&&
                File.Exists(Path.Combine(dir.FullName,"tools","RAC.MasterCli","RAC.MasterCli.csproj")))
                return dir.FullName;
        throw new InvalidOperationException("Actual repository checkout root not found.");
    }

    private static int InventoryCount(string root)
    {
        var pattern=new Regex(@"\A- \[[ xX]\] \*\*([0-9]{2}(?:\.[0-9]{2})+)\*\*",RegexOptions.CultureInvariant);
        var ids=File.ReadLines(Path.Combine(root,"docs","RAC-MASTER-INVENTARIO.md"))
            .Select(line=>pattern.Match(line)).Where(match=>match.Success).Select(match=>match.Groups[1].Value).ToArray();
        Assert.True(ids.Length>=534,"Expected full expansion inventory, not a fixture.");
        Assert.Equal(ids.Length,ids.Distinct(StringComparer.Ordinal).Count());
        return ids.Length;
    }

    private static T Read<T>(string root,string filename) where T:class
    {
        using var stream=File.OpenRead(Path.Combine(root,"docs",filename));
        if(stream.Length is <=0 or >16*1024*1024)throw new InvalidDataException("Invalid documentary report size.");
        return JsonSerializer.Deserialize<T>(stream)??throw new InvalidDataException("Null documentary report.");
    }

    private static MasterReadinessCrossCheck.Reports Versioned(string root)=>new(
        Read<MasterAudit.AuditReport>(root,"RAC-MASTER-AUDITORIA.json"),
        Read<MasterGapBacklog.BacklogReport>(root,"RAC-MASTER-LACUNAS.json"),
        Read<MasterRequirementProgress.ProgressReport>(root,"RAC-MASTER-PROGRESSO.json"),
        Read<MasterPriorityReview.ReviewReport>(root,"RAC-MASTER-REVISAO-PRIORIDADES.json"),
        Read<MasterMaturityAssessment.MaturityReport>(root,"RAC-MASTER-MATURIDADE.json"),
        Read<MasterCapabilityCatalog.CatalogReport>(root,"RAC-MASTER-CATALOGO.json"),
        Read<MasterValueScorecard.ScoreReport>(root,"RAC-MASTER-SCORECARD.json"));

    private static string Diagnose(MasterReadinessCrossCheck.Assessment result)
    {
        // Issues have fixed symbolic category and optional requirement ID only.
        // Do not print the documents, data sources, paths or evidence contents.
        var grouped=result.Issues.GroupBy(issue=>issue.Split(':')[0],StringComparer.Ordinal)
            .OrderBy(group=>group.Key,StringComparer.Ordinal)
            .Select(group=>$"{group.Key}={group.Count()}");
        return $"{result.Status}; {string.Join("; ",grouped)}; first issues: {string.Join(", ",result.Issues.Take(20))}";
    }

    private static void AssertConservative(MasterReadinessCrossCheck.Assessment result,int inventoryCount)
    {
        Assert.True(result.DocumentaryConsistent,Diagnose(result));
        Assert.Equal(inventoryCount,result.RequirementCount);
        Assert.False(result.AcceptanceVerified);
        Assert.False(result.ReadinessEstablished);
        Assert.Equal(0,result.HighestHomologatedLevel);
        Assert.False(result.ActivationAuthorized);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Actual_checkout_current_producers_are_cross_consistent_without_acceptance()
    {
        var root=CheckoutRoot();
        var expected=InventoryCount(root);
        var current=MasterReadinessCrossCheck.Assess(MasterReadinessCrossCheck.ReadReports(root));
        AssertConservative(current,expected);
    }

    [Fact]
    public void Actual_checkout_versioned_reports_are_consistent_and_match_current_producers()
    {
        var root=CheckoutRoot();
        var expected=InventoryCount(root);
        var versioned=MasterReadinessCrossCheck.Assess(Versioned(root));
        AssertConservative(versioned,expected);
        var current=MasterReadinessCrossCheck.Assess(MasterReadinessCrossCheck.ReadReports(root));
        AssertConservative(current,expected);
        Assert.Equal(current.EvidenceSha256,versioned.EvidenceSha256);
    }
}