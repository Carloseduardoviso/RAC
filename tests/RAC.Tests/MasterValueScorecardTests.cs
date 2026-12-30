using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterValueScorecardTests
{
    [Fact]
    public void Scorecard_separates_documentary_counts_from_unmeasured_business_outcomes()
    {
        var root=Path.Combine(Path.GetTempPath(),"rac-score-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"docs"));
        string[] sources=[
            "src/RAC.Application/RacStrategyEvaluator.cs",
            "src/RAC.Application/ResearchStrategyCandidates.cs",
            "src/RAC.Application/PaperStrategyShadowComparison.cs",
            "src/RAC.Application/PaperStrategyWalkForward.cs",
            "src/RAC.Application/ResearchEngineCatalog.cs",
            "src/RAC.Application/GabrielStrategyRanking.cs",
            "src/RAC.Application/ValidationChain/FinancialSourceCatalog.cs",
            "src/RAC.HistoryResearch/ResearchStrategyCatalogCli.cs",
            "src/RAC.Infrastructure/ResearchStrategyCatalogStore.cs"
        ];
        try
        {
            foreach(var source in sources)
            {
                string path=Path.Combine(root,source.Replace('/',Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path,"// test");
            }
            File.WriteAllText(Path.Combine(root,"docs","ORIGEM.md"),"Planejamento.");
            File.WriteAllLines(Path.Combine(root,"docs","RAC-MASTER-INVENTARIO.md"),[
                "- [x] **43.03** Scorecard de valor ([origem](ORIGEM.md))",
                "- [ ] **43.04** Auditoria ([origem](ORIGEM.md))",
                "- [ ] **43.05** AUDITORIA ([origem](ORIGEM.md))"
            ]);
            var score=MasterValueScorecard.Analyze(root);
            Assert.Equal(3,score.requisitos);
            Assert.Equal(0,score.requisitosHomologados);
            Assert.Equal(16,score.indicadores.Length);
            Assert.Contains(score.indicadores,metric=>metric.indicador=="Requisitos nao marcados no inventario"&&metric.numerador==2&&metric.denominador==3);
            Assert.Contains(score.indicadores,metric=>metric.indicador=="Requisitos homologados com evidencia independente"&&metric.numerador==0&&metric.denominador==3);
            Assert.Contains(score.indicadores,metric=>metric.indicador=="Requisitos sem codigo mapeado"&&metric.numerador==3&&metric.denominador==3);
            Assert.Contains(score.indicadores,metric=>metric.indicador=="Requisitos sem testes mapeados"&&metric.numerador==3&&metric.denominador==3);
            Assert.Contains(score.indicadores,metric=>metric.indicador=="Requisitos com sugestoes de duplicidade"&&metric.numerador==2&&metric.denominador==3);
            Assert.Contains(score.indicadores,metric=>metric.indicador=="Requisitos sem responsavel atribuido"&&metric.numerador==3&&metric.denominador==3);
            Assert.Contains(score.indicadores,metric=>metric.indicador=="Requisitos sem estimativa"&&metric.numerador==3&&metric.denominador==3);
            Assert.Contains(score.indicadores,metric=>metric.indicador=="Requisitos com dependencias sugeridas nao confirmadas"&&metric.numerador==0&&metric.denominador==3);
            Assert.All(score.indicadores.Where(metric=>metric.indicador=="Requisitos com dependencias sugeridas nao confirmadas"),metric=>Assert.Equal("CONTAGEM_DOCUMENTAL",metric.estado));
            Assert.False(score.autorizaOperacoesFinanceiras);
            Assert.Equal("EVIDENCIAS_PENDENTES",score.avaliacaoGeral);
            Assert.Contains(score.indicadores,metric=>metric.indicador=="Itens marcados no checklist"&&metric.numerador==1);
            Assert.Contains(score.indicadores,metric=>metric.dominio=="VALOR"&&metric.estado=="SEM_EVIDENCIA_INDEPENDENTE"&&metric.numerador is null);
            Assert.Contains(score.indicadores,metric=>metric.dominio=="SUSTENTABILIDADE"&&metric.estado=="SEM_MEDICAO_HOMOLOGADA"&&metric.numerador is null);
            var outPath=Path.Combine(root,"docs","score.json");
            MasterValueScorecard.Generate(root,outPath);
            Assert.DoesNotContain("\r",File.ReadAllText(outPath));
            MasterValueScorecard.Generate(root,outPath,check:true);
            File.AppendAllText(outPath,"desatualizado");
            Assert.Throws<InvalidOperationException>(()=>MasterValueScorecard.Generate(root,outPath,check:true));
        }
        finally {Directory.Delete(root,true);}
    }
}
