using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterSharedMappingReviewTests
{
    [Fact]
    public void Identical_code_and_test_paths_are_reciprocal_review_hints_only()
    {
        var root=Directory.CreateTempSubdirectory("rac-shared-mapping-");
        try
        {
            var docs=root.CreateSubdirectory("docs");
            var tools=root.CreateSubdirectory("tools");
            var tests=root.CreateSubdirectory("tests");
            File.WriteAllLines(Path.Combine(docs.FullName,"RAC-MASTER-INVENTARIO.md"),[
                "- [ ] **32.01** First ([origem](SOURCE.md))",
                "- [ ] **32.02** Second ([origem](SOURCE.md))",
                "- [ ] **32.03** Different ([origem](SOURCE.md))"
            ]);
            File.WriteAllText(Path.Combine(docs.FullName,"SOURCE.md"),"Planning.");
            File.WriteAllText(Path.Combine(tools.FullName,"A.cs"),"class A {}");
            File.WriteAllText(Path.Combine(tools.FullName,"B.cs"),"class B {}");
            File.WriteAllText(Path.Combine(tests.FullName,"A.cs"),"class AT {}");
            File.WriteAllText(Path.Combine(tests.FullName,"B.cs"),"class BT {}");
            File.WriteAllText(Path.Combine(docs.FullName,"RAC-MASTER-MAPEAMENTO-TECNICO.json"),
                "{\"schemaVersion\":1,\"politica\":\"consultivo\",\"mapeamentos\":["+
                "{\"id\":\"32.01\",\"codigo\":[\"tools/A.cs\",\"tools/B.cs\"],\"testes\":[\"tests/A.cs\",\"tests/B.cs\"],\"limites\":\"review\"},"+
                "{\"id\":\"32.02\",\"codigo\":[\"tools/B.cs\",\"tools/A.cs\"],\"testes\":[\"tests/B.cs\",\"tests/A.cs\"],\"limites\":\"review\"},"+
                "{\"id\":\"32.03\",\"codigo\":[\"tools/A.cs\"],\"testes\":[\"tests/A.cs\"],\"limites\":\"review\"}]}");
            var report=MasterGapBacklog.Analyze(root.FullName);
            var items=report.requisitos.ToDictionary(x=>x.id);
            Assert.Equal(["32.02"],items["32.01"].requisitosComMesmoMapeamento);
            Assert.Equal(["32.01"],items["32.02"].requisitosComMesmoMapeamento);
            Assert.Empty(items["32.03"].requisitosComMesmoMapeamento);
            Assert.All(items.Values,item=>{
                Assert.False(item.aprovado);
                Assert.True(item.revisaoHumanaObrigatoria);
                Assert.Empty(item.dependencias);
                Assert.Contains("HOMOLOGAR_EM_AMBIENTE_ISOLADO",item.lacunas);
            });
        }
        finally {root.Delete(true);}
    }
}
