using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterCapabilityCatalogTests
{
    [Fact]
    public void Catalog_lists_known_sources_without_enabling_trading_or_approval()
    {
        string root=Path.Combine(Path.GetTempPath(),"rac-catalog-"+Guid.NewGuid().ToString("N"));
        string[] files=[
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
            foreach(string source in files)
            {
                string path=Path.Combine(root,source.Replace('/',Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path,"// test fixture");
            }
            var report=MasterCapabilityCatalog.Analyze(root);
            Assert.Equal(9,report.total);
            Assert.Equal(4,report.estrategias);
            Assert.Equal(2,report.modelos);
            Assert.Equal(3,report.ferramentas);
            Assert.Equal(0,report.homologados);
            Assert.Equal(9,report.itens.Select(x=>x.id).Distinct(StringComparer.Ordinal).Count());
            Assert.All(report.itens,item=>{
                Assert.False(item.homologado);
                Assert.False(item.tradingAutorizado);
                Assert.Equal("REVISAO_HUMANA_PENDENTE",item.estadoVerificacao);
            });
            var output=Path.Combine(root,"catalogo.json");
            MasterCapabilityCatalog.Generate(root,output);
            Assert.DoesNotContain("\r",File.ReadAllText(output));
            MasterCapabilityCatalog.Generate(root,output,check:true);
            File.AppendAllText(output,"modificado");
            Assert.Throws<InvalidOperationException>(()=>MasterCapabilityCatalog.Generate(root,output,check:true));
            File.Delete(Path.Combine(root,files[0].Replace('/',Path.DirectorySeparatorChar)));
            Assert.Throws<FileNotFoundException>(()=>MasterCapabilityCatalog.Analyze(root));
        }
        finally {Directory.Delete(root,true);}
    }
}
