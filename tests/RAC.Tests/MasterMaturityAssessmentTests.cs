using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterMaturityAssessmentTests
{
    [Fact]
    public void Maturity_requires_independent_evidence_and_never_promotes_levels()
    {
        string root=Path.Combine(Path.GetTempPath(),"rac-maturity-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"docs"));
        try
        {
            File.WriteAllText(Path.Combine(root,"docs","SOURCE.md"),"Planejamento sem evidencias de homologacao.");
            File.WriteAllLines(Path.Combine(root,"docs","RAC-MASTER-INVENTARIO.md"),[
                "- [x] **43.01** Modelo de maturidade ([origem](SOURCE.md))",
                "- [ ] **43.02** Catalogo interno ([origem](SOURCE.md))"
            ]);
            var report=MasterMaturityAssessment.Analyze(root);
            Assert.Equal(8,report.niveis.Length);
            Assert.Equal(0,report.nivelHomologado);
            Assert.Equal(2,report.totalRequisitos);
            Assert.Equal(0,report.requisitosComAceiteComprovado);
            Assert.Equal(2,report.requisitosSemRevisaoConcluida);
            Assert.Equal(2,report.evidenciasPendenteVerificacao);
            Assert.All(report.niveis,level=>{
                Assert.Equal("SEM_HOMOLOGACAO_VERIFICADA",level.status);
                Assert.False(level.homologado);
                Assert.NotEmpty(level.criteriosPendentes);
            });
            Assert.Equal(Enumerable.Range(1,8).ToArray(),report.niveis.Select(x=>x.nivel).ToArray());
            var path=Path.Combine(root,"docs","maturity.json");
            MasterMaturityAssessment.Generate(root,path);
            Assert.DoesNotContain("\r",File.ReadAllText(path));
            MasterMaturityAssessment.Generate(root,path,check:true);
            File.AppendAllText(path,"alterado");
            Assert.Throws<InvalidOperationException>(()=>
                MasterMaturityAssessment.Generate(root,path,check:true));
        }
        finally {Directory.Delete(root,true);}
    }
}
