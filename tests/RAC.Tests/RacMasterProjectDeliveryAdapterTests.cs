using RAC.Application;
using RAC.MasterCli;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RAC.Tests;

public sealed class RacMasterProjectDeliveryAdapterTests
{
    private static readonly DateTimeOffset Now=DateTimeOffset.Parse("2026-12-22T12:00:00Z");
    private static RacProjectDeliveryItem Item(string requirement)=>new("delivery",requirement,"owner","Implement",
        Now.AddDays(1),2,[],["tested"]);
    private static string PathOf(string root,string name)=>Path.Combine(root,"docs",name);
    private static string Digest(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void Fixture(string root)
    {
        Directory.CreateDirectory(Path.Combine(root,"docs"));
        File.WriteAllLines(PathOf(root,"RAC-MASTER-INVENTARIO.md"),[
            "- [x] **22.06** Example marked ([origem](SOURCE.md))",
            "- [ ] **22.08** Example open ([origem](SOURCE.md))"]);
        File.WriteAllText(PathOf(root,"SOURCE.md"),"Planning only.");
        MasterRequirementProgress.Generate(root,PathOf(root,"RAC-MASTER-PROGRESSO.json"));
    }

    [Fact]
    public void Real_generator_fixture_binds_fixed_files_and_does_not_grant_acceptance()
    {
        using var temp=new Temp();
        Fixture(temp.Root);
        var inventory=Digest(PathOf(temp.Root,"RAC-MASTER-INVENTARIO.md"));
        var progress=Digest(PathOf(temp.Root,"RAC-MASTER-PROGRESSO.json"));
        var report=RacMasterProjectDeliveryAdapter.Evaluate(temp.Root,[Item("22.06")],[],Now);
        Assert.Equal(inventory,report.InventorySha256);
        Assert.Equal(progress,report.ProgressSha256);
        Assert.Equal(2,report.KnownRequirementCount);
        Assert.True(report.InventoryMembershipMatched);
        Assert.False(report.IndependentEvidenceVerified);
        Assert.False(report.HomologationAuthorized);
        Assert.False(report.GitSynchronizationAuthorized);
        Assert.Equal("AWAITING_ACCEPTANCE_EVIDENCE",Assert.Single(report.Plan.Deliveries).Status);
        Assert.False(report.Plan.MasterInventoryVerified);
        Assert.Equal(inventory,Digest(PathOf(temp.Root,"RAC-MASTER-INVENTARIO.md")));
        Assert.Equal(progress,Digest(PathOf(temp.Root,"RAC-MASTER-PROGRESSO.json")));
    }

    [Fact]
    public void Unknown_requirement_is_not_admitted_by_callers()
    {
        using var temp=new Temp();
        Fixture(temp.Root);
        var report=RacMasterProjectDeliveryAdapter.Evaluate(temp.Root,[Item("99.99")],[],Now);
        Assert.Equal("INVALID_PLAN",report.Plan.Status);
        Assert.Contains("UNKNOWN_MASTER_REQUIREMENT",report.Plan.Reasons);
        Assert.Null(report.BoundPlanSha256);
    }

    [Fact]
    public void Changed_inventory_requires_matching_progress_before_planning()
    {
        using var temp=new Temp();
        Fixture(temp.Root);
        File.AppendAllText(PathOf(temp.Root,"RAC-MASTER-INVENTARIO.md"),Environment.NewLine+"- [ ] **22.09** Missing progress");
        Assert.Throws<InvalidDataException>(()=>RacMasterProjectDeliveryAdapter.Evaluate(temp.Root,[Item("22.09")],[],Now));
    }

    [Theory]
    [InlineData("id","22.99")]
    [InlineData("checklist","NAO_MARCADO")]
    [InlineData("homologado","true")]
    [InlineData("requerRevisaoHumana","false")]
    public void Forged_progress_fields_cannot_pass_membership_validation(string field,string value)
    {
        using var temp=new Temp();
        Fixture(temp.Root);
        var path=PathOf(temp.Root,"RAC-MASTER-PROGRESSO.json");
        var json=JsonNode.Parse(File.ReadAllText(path))!;
        var item=json["requisitos"]![0]!;
        if(field is "homologado" or "requerRevisaoHumana")item[field]=bool.Parse(value);
        else item[field]=value;
        File.WriteAllText(path,json.ToJsonString());
        Assert.Throws<InvalidDataException>(()=>RacMasterProjectDeliveryAdapter.Evaluate(temp.Root,[Item("22.06")],[],Now));
    }

    [Fact]
    public void Duplicate_json_keys_and_duplicate_inventory_entries_are_rejected()
    {
        using var temp=new Temp();
        Fixture(temp.Root);
        var path=PathOf(temp.Root,"RAC-MASTER-PROGRESSO.json");
        File.WriteAllText(path,File.ReadAllText(path).Replace("\"schemaVersion\": 1","\"schemaVersion\": 1, \"schemaVersion\": 1"));
        Assert.Throws<InvalidDataException>(()=>RacMasterProjectDeliveryAdapter.Evaluate(temp.Root,[Item("22.06")],[],Now));
        Fixture(temp.Root);
        File.AppendAllText(PathOf(temp.Root,"RAC-MASTER-INVENTARIO.md"),Environment.NewLine+"- [ ] **22.06** Duplicate");
        Assert.Throws<InvalidDataException>(()=>RacMasterProjectDeliveryAdapter.Evaluate(temp.Root,[Item("22.06")],[],Now));
    }

    [Fact]
    public void Plan_binding_changes_when_snapshot_bytes_change_even_for_same_ids()
    {
        using var temp=new Temp();
        Fixture(temp.Root);
        var before=RacMasterProjectDeliveryAdapter.Evaluate(temp.Root,[Item("22.06")],[],Now);
        File.AppendAllText(PathOf(temp.Root,"RAC-MASTER-PROGRESSO.json"),Environment.NewLine);
        var after=RacMasterProjectDeliveryAdapter.Evaluate(temp.Root,[Item("22.06")],[],Now);
        Assert.NotNull(before.BoundPlanSha256);
        Assert.Equal(before.Plan.EvidenceSha256,after.Plan.EvidenceSha256);
        Assert.NotEqual(before.ProgressSha256,after.ProgressSha256);
        Assert.NotEqual(before.BoundPlanSha256,after.BoundPlanSha256);
        Assert.False(after.HomologationAuthorized);
    }

    [Fact]
    public void Current_checkout_document_pair_is_consumed_without_mutation()
    {
        var root=new DirectoryInfo(AppContext.BaseDirectory);
        while(root is not null&&!File.Exists(PathOf(root.FullName,"RAC-MASTER-INVENTARIO.md")))root=root.Parent;
        Assert.NotNull(root);
        var inventory=PathOf(root.FullName,"RAC-MASTER-INVENTARIO.md");
        var progress=PathOf(root.FullName,"RAC-MASTER-PROGRESSO.json");
        var hashes=new[]{Digest(inventory),Digest(progress)};
        var result=RacMasterProjectDeliveryAdapter.Evaluate(root.FullName,[Item("22.06")],[],Now);
        Assert.True(result.InventoryMembershipMatched);
        Assert.True(result.KnownRequirementCount>=30);
        Assert.Equal("PLANNING_ONLY",result.Plan.Status);
        Assert.Equal(hashes,new[]{result.InventorySha256,result.ProgressSha256});
        Assert.Equal(hashes,new[]{Digest(inventory),Digest(progress)});
    }

    private sealed class Temp:IDisposable
    {
        public string Root {get;}=Directory.CreateTempSubdirectory("rac-project-master-").FullName;
        public void Dispose()=>Directory.Delete(Root,true);
    }
}
