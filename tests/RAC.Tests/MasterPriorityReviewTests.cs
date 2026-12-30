using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterPriorityReviewTests
{
    [Fact]
    public void Review_does_not_invent_benefit_or_authorize_any_requirement()
    {
        string root=Path.Combine(Path.GetTempPath(),"rac-review-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"docs"));
        try
        {
            File.WriteAllLines(Path.Combine(root,"docs","RAC-MASTER-INVENTARIO.md"),[
                "- [x] **43.05** Revisar prioridades ([origem](SOURCE.md))",
                "- [ ] **43.06** Consolidar lacunas ([origem](SOURCE.md))"
            ]);
            File.WriteAllText(Path.Combine(root,"docs","SOURCE.md"),"Planejamento.");
            var report=MasterPriorityReview.Analyze(root);
            Assert.Equal(2,report.total);
            Assert.Equal(2,report.semBeneficioComprovado);
            Assert.All(report.revisoes,item=>
            {
                Assert.Equal("NAO_COMPROVADO",item.beneficioRealizado);
                Assert.Equal("NAO_APRESENTADA",item.evidenciaBeneficio);
                Assert.Equal("REVISAR",item.recomendacao);
                Assert.True(item.decisaoHumanaObrigatoria);
                Assert.False(item.aprovado);
                Assert.Contains("COMPROVAR_BENEFICIO_REALIZADO",item.pendencias);
            });
            string output=Path.Combine(root,"docs","review.json");
            MasterPriorityReview.Generate(root,output);
            Assert.DoesNotContain("\r",File.ReadAllText(output));
            MasterPriorityReview.Generate(root,output,check:true);
            File.AppendAllText(output,"desatualizado");
            Assert.Throws<InvalidOperationException>(()=>
                MasterPriorityReview.Generate(root,output,check:true));
        }
        finally {Directory.Delete(root,true);}
    }
}
