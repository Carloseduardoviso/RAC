using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterRequirementProgressTests
{
    [Fact]
    public void Historical_execution_evidence_never_grants_homologation()
    {
        var root=Directory.CreateTempSubdirectory("rac-progress-history-");
        try
        {
            foreach(var dir in new[]{"docs","tools","tests"}) root.CreateSubdirectory(dir);
            string P(string path)=>Path.Combine(root.FullName,path);
            File.WriteAllText(P("docs/RAC-MASTER-INVENTARIO.md"),"- [ ] **23.24** Abstencao ([origem](SOURCE.md))");
            File.WriteAllText(P("docs/SOURCE.md"),"Plano.");
            File.WriteAllText(P("tools/Mapped.cs"),"public class Mapped {}");
            var paths=Enumerable.Range(1,24).Select(i=>$"tests/Mapped{i}Tests.cs").ToArray();
            foreach(var path in paths) File.WriteAllText(P(path),"public class MappedTests {}");
            File.WriteAllText(P("docs/RAC-MASTER-MAPEAMENTO-TECNICO.json"),
                System.Text.Json.JsonSerializer.Serialize(new {schemaVersion=1,politica="consultivo",
                    mapeamentos=new[]{new {id="23.24",codigo=new[]{"tools/Mapped.cs"},testes=paths,limites="Sem homologacao"}}}));
            var evidence=P("docs/ETAPA-23-24-ABSTENCAO.md");
            Assert.Equal("CODIGO_E_TESTES_MAPEADOS_NAO_VERIFICADOS",MasterRequirementProgress.Analyze(root.FullName).requisitos.Single().estado);
            File.WriteAllText(evidence,"8a6f356bbe2d47711a7fb8b30c367cb7084b19d5\n160/160 aprovados, zero falhas e zero ignorados; TEST_EXIT=0.");
            var report=MasterRequirementProgress.Analyze(root.FullName);
            var item=Assert.Single(report.requisitos);
            Assert.Equal("EVIDENCIA_HISTORICA_DE_TESTES_EXECUTADOS",item.estado);
            Assert.False(item.homologado);
            Assert.True(item.requerRevisaoHumana);
            Assert.Equal(0,report.homologados);
            File.WriteAllText(evidence,"TEST_EXIT=1");
            Assert.Equal("CODIGO_E_TESTES_MAPEADOS_NAO_VERIFICADOS",MasterRequirementProgress.Analyze(root.FullName).requisitos.Single().estado);
        }
        finally {root.Delete(true);}
    }

    [Fact]
    public void Progress_does_not_turn_checkboxes_or_mappings_into_homologation()
    {
        var root=Directory.CreateTempSubdirectory("rac-progress-");
        try
        {
            foreach(var dir in new[]{"docs","tools","tests"}) root.CreateSubdirectory(dir);
            File.WriteAllLines(Path.Combine(root.FullName,"docs","RAC-MASTER-INVENTARIO.md"),[
                "- [x] **32.06** Consolidar lacunas ([origem](SOURCE.md))",
                "- [ ] **43.06** Revisar prioridades ([origem](SOURCE.md))"
            ]);
            File.WriteAllText(Path.Combine(root.FullName,"docs","SOURCE.md"),"Plano.");
            File.WriteAllText(Path.Combine(root.FullName,"tools","Mapped.cs"),"public class Mapped {}");
            File.WriteAllText(Path.Combine(root.FullName,"tests","MappedTests.cs"),"public class MappedTests {}");
            File.WriteAllText(Path.Combine(root.FullName,"docs","RAC-MASTER-MAPEAMENTO-TECNICO.json"),
                "{\"schemaVersion\":1,\"politica\":\"consultivo\",\"mapeamentos\":[{\"id\":\"32.06\",\"codigo\":[\"tools/Mapped.cs\"],\"testes\":[\"tests/MappedTests.cs\"],\"limites\":\"Sem homologacao\"}]}");
            var report=MasterRequirementProgress.Analyze(root.FullName);
            Assert.Equal(2,report.totalRequisitos);
            Assert.Equal(1,report.checklistMarcado);
            Assert.Equal(1,report.codigoETestesMapeados);
            Assert.Equal(0,report.homologados);
            Assert.False(report.percentualGlobalDisponivel);
            Assert.Equal(["32.06","43.06"],report.requisitos.Select(x=>x.id));
            Assert.All(report.requisitos,x=>{
                Assert.True(x.requerRevisaoHumana);
                Assert.False(x.homologado);
                Assert.Equal(x.maturidadeTecnica,x.estado);
            });
            Assert.Single(report.requisitos[0].codigoMapeado);
            Assert.Single(report.requisitos[0].testesMapeados);
            Assert.Equal("CODIGO_E_TESTES_MAPEADOS_NAO_VERIFICADOS",report.requisitos[0].maturidadeTecnica);
            Assert.Equal("SEM_MAPEAMENTO_TECNICO",report.requisitos[1].maturidadeTecnica);
            Assert.All(report.requisitos,x=>Assert.NotEmpty(x.fundamentoMaturidade));
            Assert.Empty(report.requisitos[1].codigoMapeado);
            Assert.Empty(report.requisitos[1].testesMapeados);
            var output=Path.Combine(root.FullName,"docs","progress.json");
            MasterRequirementProgress.Generate(root.FullName,output);
            Assert.DoesNotContain("\r",File.ReadAllText(output));
            MasterRequirementProgress.Generate(root.FullName,output,true);
            File.AppendAllText(output,"alterado");
            Assert.Throws<InvalidOperationException>(()=>
                MasterRequirementProgress.Generate(root.FullName,output,true));
        }
        finally {root.Delete(true);}
    }
}
