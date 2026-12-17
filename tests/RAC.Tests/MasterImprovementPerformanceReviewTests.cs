using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterImprovementPerformanceReviewTests
{
    private sealed class Fixture:IDisposable
    {
        public string Root {get;}=Path.Combine(Path.GetTempPath(),"rac-review-"+Guid.NewGuid().ToString("N"));
        public string Registry=>Path.Combine(Root,"registry.json");
        public string Input=>Path.Combine(Root,"observations.json");
        public string Inventory=>Path.Combine(Root,"docs","RAC-MASTER-INVENTARIO.md");
        public string Output=>Path.Combine(Root,"report.json");
        public Fixture()
        {
            Directory.CreateDirectory(Path.Combine(Root,"docs"));
            string[] files=[
                "src/RAC.Application/RacStrategyEvaluator.cs",
                "src/RAC.Application/ResearchStrategyCandidates.cs",
                "src/RAC.Application/PaperStrategyShadowComparison.cs",
                "src/RAC.Application/PaperStrategyWalkForward.cs",
                "src/RAC.Application/ResearchEngineCatalog.cs",
                "src/RAC.Application/GabrielStrategyRanking.cs",
                "src/RAC.Application/ValidationChain/FinancialSourceCatalog.cs",
                "src/RAC.HistoryResearch/ResearchStrategyCatalogCli.cs",
                "src/RAC.Infrastructure/ResearchStrategyCatalogStore.cs",
                "docs/ORIGEM.md"
            ];
            foreach(var file in files)
            {
                string path=Path.Combine(Root,file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path,"fixture");
            }
            File.WriteAllLines(Inventory,[
                "- [x] **44.01** Registro ([origem](ORIGEM.md))",
                "- [ ] **44.06** Revisao ([origem](ORIGEM.md))"
            ]);
            File.WriteAllText(Registry,JsonSerializer.Serialize(new[]{
                new Improvement{Id="MEL-000001",Type="INCIDENTE",Title="Incidente declarado",Requirement="44.06"},
                new Improvement{Id="MEL-000002",Type="FEEDBACK",Title="Feedback declarado",Requirement="44.06"}
            }));
            Set([]);
        }
        public void Set(ImprovementPerformanceReview.Observation[] items)=>
            File.WriteAllText(Input,JsonSerializer.Serialize(new ImprovementPerformanceReview.ReviewInput(1,new DateOnly(2026,12,17),items)));
        public ImprovementPerformanceReview.ReviewReport Analyze()=>ImprovementPerformanceReview.Analyze(Root,Registry,Input);
        public void Generate(bool check=false)=>ImprovementPerformanceReview.Generate(Root,Registry,Input,Output,check);
        public void Dispose()=>Directory.Delete(Root,true);
    }
    private static ImprovementPerformanceReview.Observation Entry()=>new("REV-000001","DESEMPENHO","44.06",null,
        "Componente de teste","PAPER",new DateOnly(2026,12,10),new DateOnly(2026,12,16),
        "Medicao declarada","Referencia de teste",null,null,
        new("Latencia","ms","MENOR_MELHOR",150m,100m,new DateOnly(2026,12,1),new DateOnly(2026,12,9),
            "baseline","resultado",true),"MANTER","Investigar comparabilidade");

    [Fact]
    public void Empty_input_reports_registry_gaps_and_documentary_context_without_metrics()
    {
        using var f=new Fixture();
        f.Generate(); f.Generate(check:true);
        var report=f.Analyze();
        Assert.Empty(report.itens);
        Assert.Equal(2,report.registrosSemRevisao.Length);
        Assert.Equal(2,report.contextoDocumental.requisitos);
        Assert.Equal(0,report.contextoDocumental.requisitosHomologados);
    }

    [Theory]
    [InlineData("MENOR_MELHOR",100,"MELHORA_DECLARADA",-50)]
    [InlineData("MAIOR_MELHOR",100,"REGRESSAO_DECLARADA",-50)]
    [InlineData("MENOR_MELHOR",150,"SEM_VARIACAO_DECLARADA",0)]
    public void Comparable_declarations_compute_absolute_delta_without_verifying_or_authorizing(
        string direction,int measured,string state,int delta)
    {
        using var f=new Fixture();
        var o=Entry();
        f.Set([o with {medicao=o.medicao! with {direcao=direction,resultado=measured}}]);
        var item=Assert.Single(f.Analyze().itens);
        Assert.Equal(state,item.estadoMedicao);
        Assert.Equal((decimal)delta,item.variacaoAbsoluta);
        Assert.False(item.evidenciaVerificada);
        Assert.False(item.aprovado);
        Assert.False(item.alteracaoAutorizada);
    }

    [Fact]
    public void Missing_baseline_or_noncomparable_method_does_not_invent_delta()
    {
        using var f=new Fixture();
        var o=Entry();
        f.Set([o with {medicao=o.medicao! with {metodoComparavel=false}},
            o with {id="REV-000002",categoria="VALOR_REALIZADO",medicao=null}]);
        var report=f.Analyze();
        Assert.Equal("SEM_COMPARACAO_VALIDADA",report.itens[0].estadoMedicao);
        Assert.Equal("NAO_MEDIDO",report.itens[1].estadoMedicao);
        Assert.All(report.itens,i=>Assert.Null(i.variacaoAbsoluta));
        Assert.Equal(2,report.comPendencias);
    }

    [Fact]
    public void Incident_and_feedback_links_are_not_implicit_resolution()
    {
        using var f=new Fixture();
        var o=Entry();
        f.Set([o with {categoria="INCIDENTE",proposta="MEL-000001",medicao=null,
            severidade="ALTA",estadoIncidente="ABERTO",acaoProposta="CORRIGIR"},
            o with {id="REV-000002",categoria="FEEDBACK",proposta="MEL-000002",medicao=null,
                acaoProposta="AVALIAR_APOSENTADORIA"}]);
        var report=f.Analyze();
        Assert.Empty(report.registrosSemRevisao);
        Assert.Equal(1,report.incidentesAbertosDeclarados);
        Assert.Equal("INVESTIGAR_CORRECAO",report.itens[0].recomendacao);
        Assert.All(report.itens,i=>Assert.False(i.alteracaoAutorizada));
    }

    [Fact]
    public void Invalid_observations_preserve_previous_report()
    {
        using var f=new Fixture();
        f.Generate();
        var previous=File.ReadAllBytes(f.Output);
        var o=Entry();
        foreach(var invalid in new ImprovementPerformanceReview.Observation[][]{
            [o,o],[o with {requisito="99.99"}],[o with {proposta="MEL-999999"}],
            [o with {ambiente="INEXISTENTE"}],[o with {fim=new DateOnly(2026,12,18)}],
            [o with {medicao=o.medicao! with {fimBaseline=new DateOnly(2026,12,10)}}],
            [o with {acaoProposta="APOSENTAR_AGORA"}],[o with {justificativaAcao=null}],
            [o with {severidade="ALTA"}]
        })
        {
            f.Set(invalid);
            Assert.Throws<InvalidDataException>(()=>f.Generate());
            Assert.Equal(previous,File.ReadAllBytes(f.Output));
        }
    }

    [Fact]
    public void Stale_check_and_source_overwrite_fail_closed()
    {
        using var f=new Fixture();
        f.Generate();
        f.Set([Entry()]);
        Assert.Throws<InvalidOperationException>(()=>f.Generate(check:true));
        foreach(var path in new[]{f.Registry,f.Input,f.Inventory})
        {
            var original=File.ReadAllBytes(path);
            Assert.Throws<ArgumentException>(()=>ImprovementPerformanceReview.Generate(f.Root,f.Registry,f.Input,path));
            Assert.Equal(original,File.ReadAllBytes(path));
        }
    }
}
