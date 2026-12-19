using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterGapDuplicateCandidatesTests
{
    [Fact]
    public void Equivalent_descriptions_are_reciprocal_hints_not_confirmed_duplicates()
    {
        var root=Path.Combine(Path.GetTempPath(),"rac-gap-duplicates-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"docs"));
        try
        {
            File.WriteAllLines(Path.Combine(root,"docs","RAC-MASTER-INVENTARIO.md"),[
                "- [ ] **32.06** Revisar  evidência ([origem](A.md))",
                "- [x] **32.01** REVISAR evide\u0302ncia ([origem](B.md))",
                "- [ ] **32.05** Não revisar evidência ([origem](A.md))",
                "- [ ] **32.04** Revisar evidências ([origem](B.md))",
                "- [ ] **32.03** Revisar evidência ([origem](A.md))"
            ]);
            var report=MasterGapBacklog.Analyze(root);
            var items=report.requisitos.ToDictionary(x=>x.id);
            Assert.Equal(5,report.total);
            Assert.Equal(["32.03","32.06"],items["32.01"].possiveisDuplicidades);
            Assert.Equal(["32.01","32.06"],items["32.03"].possiveisDuplicidades);
            Assert.Equal(["32.01","32.03"],items["32.06"].possiveisDuplicidades);
            Assert.Empty(items["32.04"].possiveisDuplicidades);
            Assert.Empty(items["32.05"].possiveisDuplicidades);
            Assert.All(report.requisitos,item=>{
                Assert.True(item.revisaoHumanaObrigatoria);
                Assert.False(item.aprovado);
                Assert.Empty(item.dependencias);
                Assert.Equal("NAO_ATRIBUIDO",item.responsavel);
            });
            Assert.Equal(MasterGapBacklog.Serialize(report),MasterGapBacklog.Serialize(MasterGapBacklog.Analyze(root)));
        }
        finally {Directory.Delete(root,true);}
    }
}