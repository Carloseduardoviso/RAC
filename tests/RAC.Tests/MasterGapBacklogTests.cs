using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterGapBacklogTests
{
    [Theory]
    [InlineData("08", false)]
    [InlineData("09", true)]
    public void Backlog_distinguishes_existing_and_missing_stage_references(string reference, bool missing)
    {
        var root=Path.Combine(Path.GetTempPath(),"rac-reference-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"docs"));
        try
        {
            File.WriteAllLines(Path.Combine(root,"docs","RAC-MASTER-INVENTARIO.md"),[
                "- [ ] **08.01** Existing ([origem](SOURCE.md))",
                "- [ ] **43.06** Review ([origem](SOURCE.md))"
            ]);
            File.WriteAllText(Path.Combine(root,"docs","SOURCE.md"),"Planning.");
            File.WriteAllText(Path.Combine(root,"docs","ETAPA-24-43-PLANO-DIRETOR.md"),
                "## Etapa 43 - Review\nPrioridade proposta: P6. Converg\u00eancia/depend\u00eancias de refer\u00eancia: "+reference+".\n");
            var item=MasterGapBacklog.Analyze(root).requisitos.Single(x=>x.id=="43.06");
            Assert.Equal(missing,item.lacunas.Contains("REVISAR_REFERENCIA_DE_ETAPA_INEXISTENTE"));
            Assert.Equal(missing ? new[]{reference} : Array.Empty<string>(),item.referenciasDeEtapasInexistentes);
            Assert.Equal(reference,Assert.Single(Assert.Single(item.dependenciasSugeridas).etapasRelacionadas));
            Assert.False(item.dependenciasSugeridas[0].confirmada);
            Assert.Empty(item.dependencias);
            Assert.False(item.aprovado);
        }
        finally {Directory.Delete(root,true);}
    }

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
            File.WriteAllText(Path.Combine(root,"docs","ETAPA-24-43-PLANO-DIRETOR.md"),
                "## Etapa 43 - Maturidade\nPrioridade proposta: P6. Convergência/dependências de referência: 08.16,20,21,22,40,42,43. Revisar 99.01 e 77.\n");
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
            Assert.All(report.requisitos,item=>
            {
                Assert.Contains("REVISAR_REFERENCIA_DE_ETAPA_INEXISTENTE",item.lacunas);
                Assert.Equal(new[]{"08","20","21","22","40","42"},item.referenciasDeEtapasInexistentes);
            });
            Assert.Contains("MAPEAR_CODIGO",report.requisitos[1].lacunas);
            Assert.DoesNotContain("MAPEAR_CODIGO",report.requisitos[0].lacunas);
            Assert.All(report.requisitos,item=>{
                Assert.Single(item.dependenciasSugeridas);
                Assert.False(item.dependenciasSugeridas[0].confirmada);
                Assert.Equal(["08","20","21","22","40","42"],item.dependenciasSugeridas[0].etapasRelacionadas);
                Assert.Contains("ambiente isolado",item.criterioAceiteVerificavel);
            });
            string output=Path.Combine(root,"docs","lacunas.json");
            MasterGapBacklog.Generate(root,output);
            Assert.DoesNotContain("\r",File.ReadAllText(output));
            MasterGapBacklog.Generate(root,output,true);
            File.AppendAllText(output,"alterado");
            Assert.Throws<InvalidOperationException>(()=>MasterGapBacklog.Generate(root,output,true));
        }
        finally {Directory.Delete(root,true);}
    }
}
