using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterGapBacklogTests
{
    [Fact]
    public void Backlog_preserves_uncertainty_and_rejects_stale_report()
    {
        var root=Path.Combine(Path.GetTempPath(),"rac-gaps-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"docs"));
        Directory.CreateDirectory(Path.Combine(root,"tools"));
        Directory.CreateDirectory(Path.Combine(root,"tests"));
        try
        {
            File.WriteAllLines(Path.Combine(root,"docs","RAC-MASTER-INVENTARIO.md"),[
                "- [x] **43.04** Auditoria de capacidades ([origem](SOURCE.md))",
                "- [ ] **43.06** Consolidar lacunas ([origem](SOURCE.md))"
            ]);
            File.WriteAllText(Path.Combine(root,"docs","SOURCE.md"),"Planejamento.");
            File.WriteAllText(Path.Combine(root,"tools","Audit.cs"),"public sealed class Audit {}");
            File.WriteAllText(Path.Combine(root,"tests","AuditTests.cs"),"public sealed class AuditTests {}");
            File.WriteAllText(Path.Combine(root,"docs","RAC-MASTER-MAPEAMENTO-TECNICO.json"),
                "{\"schemaVersion\":1,\"politica\":\"test\",\"mapeamentos\":[{\"id\":\"43.04\",\"codigo\":[\"tools/Audit.cs\"],\"testes\":[\"tests/AuditTests.cs\"],\"limites\":\"Revisar.\"}]}");
            var report=MasterGapBacklog.Analyze(root);
            Assert.Equal(2,report.total);
            Assert.Equal(1,report.comMapeamentoTecnico);
            Assert.Equal(1,report.semMapeamentoTecnico);
            Assert.All(report.requisitos,item=>
            {
                Assert.True(item.revisaoHumanaObrigatoria);
                Assert.False(item.aprovado);
                Assert.Equal("REVISAO_PENDENTE",item.estadoVerificacao);
                Assert.Equal("NAO_ATRIBUIDO",item.responsavel);
                Assert.Equal("NAO_ESTIMADA",item.estimativa);
                Assert.Empty(item.possiveisDuplicidades);
            });
            Assert.Contains("MAPEAR_CODIGO",report.requisitos[1].lacunas);
            Assert.DoesNotContain("MAPEAR_CODIGO",report.requisitos[0].lacunas);
            string output=Path.Combine(root,"docs","lacunas.json");
            MasterGapBacklog.Generate(root,output);
            MasterGapBacklog.Generate(root,output,true);
            File.AppendAllText(output,"alterado");
            Assert.Throws<InvalidOperationException>(()=>MasterGapBacklog.Generate(root,output,true));
        }
        finally {Directory.Delete(root,true);}
    }
}
