using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterImprovementTechnologyRadarTests
{
    private sealed class Fixture:IDisposable
    {
        public string Root {get;}=Path.Combine(Path.GetTempPath(),"rac-radar-"+Guid.NewGuid().ToString("N"));
        public string Input=>Path.Combine(Root,"observations.json");
        public string Inventory=>Path.Combine(Root,"inventory.md");
        public string Output=>Path.Combine(Root,"radar.json");
        public static DateOnly Reference=>new(2026,12,17);
        public Fixture()
        {
            Directory.CreateDirectory(Root);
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
                "docs/ETAPA-EXEMPLO.md"
            ];
            foreach(var file in files)
            {
                string path=Path.Combine(Root,file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path,"fixture");
            }
            File.WriteAllText(Inventory,"- [ ] **13.01** Modelos locais\n- [ ] **44.05** Radar\n");
            Set([]);
        }
        public void Set(ImprovementTechnologyRadar.Observation[] items,DateOnly? reference=null)=>
            File.WriteAllText(Input,JsonSerializer.Serialize(new ImprovementTechnologyRadar.RadarInput(1,reference??Reference,items)));
        public ImprovementTechnologyRadar.RadarReport Analyze()=>ImprovementTechnologyRadar.Analyze(Root,Input,Inventory);
        public void Generate(bool check=false)=>ImprovementTechnologyRadar.Generate(Root,Input,Inventory,Output,check);
        public void Dispose()=>Directory.Delete(Root,true);
    }

    private static ImprovementTechnologyRadar.Observation Entry()=>new("RAD-000001","MODELO_LOCAL","Modelo de teste",
        "13.01","URL_HTTPS","https://example.org/release",new DateOnly(2026,12,1),new DateOnly(2026,12,31),
        "Observacao declarada","Avaliar em isolamento","1.0","Licenca declarada",0m,0m,true,"Teste documentado",["CAT-MOD-001"]);

    [Fact]
    public void Internal_plan_is_not_primary_evidence_and_unknown_cost_is_not_zero()
    {
        using var f=new Fixture();
        f.Set([Entry() with {tipoFonte="PLANO_INTERNO",fonte="docs/ETAPA-EXEMPLO.md",versao=null,licenca=null,
            custoInicialBrl=null,custoExternoMensalBrl=null,execucaoLocal=null,revisarAte=null}]);
        var original=File.ReadAllBytes(f.Input);
        f.Generate(); f.Generate(check:true);
        var item=Assert.Single(f.Analyze().itens);
        Assert.Equal("INFORMACOES_PENDENTES",item.estado);
        Assert.Contains("OBTER_FONTE_PRIMARIA_ATUAL",item.pendencias);
        Assert.Contains("CONFIRMAR_CUSTOS_EXTERNOS",item.pendencias);
        Assert.Null(item.observacao.custoInicialBrl);
        Assert.False(item.fonteVerificada);
        Assert.False(item.aprovado);
        Assert.False(item.instalacaoAutorizada);
        Assert.Equal(original,File.ReadAllBytes(f.Input));
        string internalSource=Path.Combine(f.Root,"docs/ETAPA-EXEMPLO.md");
        string catalogSource=Path.Combine(f.Root,"src/RAC.Application/ResearchEngineCatalog.cs");
        foreach(var path in new[]{internalSource,catalogSource})
        {
            var bytes=File.ReadAllBytes(path);
            Assert.Throws<ArgumentException>(()=>ImprovementTechnologyRadar.Generate(f.Root,f.Input,f.Inventory,path));
            Assert.Equal(bytes,File.ReadAllBytes(path));
        }
    }

    [Fact]
    public void All_declared_free_local_fields_only_make_candidate_ready_for_human_review()
    {
        using var f=new Fixture();
        f.Set([Entry()]);
        var report=f.Analyze();
        Assert.Equal(1,report.paraRevisaoHumana);
        var item=Assert.Single(report.itens);
        Assert.Equal("PRONTA_PARA_REVISAO_HUMANA",item.estado);
        Assert.True(item.revisaoHumanaObrigatoria);
        Assert.False(item.fonteVerificada);
        Assert.False(item.instalacaoAutorizada);
    }

    [Fact]
    public void Costs_external_execution_and_expiry_remain_restrictions()
    {
        using var f=new Fixture();
        f.Set([Entry() with {custoInicialBrl=1m,execucaoLocal=false,revisarAte=new DateOnly(2026,12,16)}]);
        var item=Assert.Single(f.Analyze().itens);
        Assert.Equal("EVIDENCIA_EXPIRADA",item.estado);
        Assert.Contains("CUSTO_EXTERNO_DECLARADO",item.restricoes);
        Assert.Contains("EXECUCAO_NAO_LOCAL",item.restricoes);
        Assert.False(item.aprovado);
        Assert.False(item.instalacaoAutorizada);
    }

    [Fact]
    public void Regulatory_and_market_observations_do_not_require_model_costs()
    {
        using var f=new Fixture();
        var observation=Entry() with {categoria="REGULATORIO",requisito="44.05",versao=null,licenca=null,
            custoInicialBrl=null,custoExternoMensalBrl=null,execucaoLocal=null};
        f.Set([observation,observation with {id="RAD-000002",categoria="MERCADO"}]);
        var report=f.Analyze();
        Assert.Equal(2,report.paraRevisaoHumana);
        Assert.All(report.itens,i=>Assert.False(i.aprovado));
    }

    [Fact]
    public void Invalid_observations_fail_without_replacing_report()
    {
        using var f=new Fixture();
        f.Generate();
        var previous=File.ReadAllBytes(f.Output);
        foreach(var invalid in new ImprovementTechnologyRadar.Observation[][]{
            [Entry(),Entry()],
            [Entry() with {requisito="99.99"}],
            [Entry() with {categoria="DESCONHECIDA"}],
            [Entry() with {catalogoRelacionado=["CAT-INVALIDO"]}],
            [Entry() with {fonte="http://example.org"}],
            [Entry() with {fonte="https://user:password@example.org"}],
            [Entry() with {tipoFonte="PLANO_INTERNO",fonte="docs/../outro.md"}],
            [Entry() with {observadoEm=new DateOnly(2026,12,18)}],
            [Entry() with {revisarAte=new DateOnly(2026,11,30)}],
            [Entry() with {custoInicialBrl=-1m}]
        })
        {
            f.Set(invalid);
            Assert.Throws<InvalidDataException>(()=>f.Generate());
            Assert.Equal(previous,File.ReadAllBytes(f.Output));
        }
    }

    [Fact]
    public void Reference_date_change_invalidates_report_and_inputs_are_protected()
    {
        using var f=new Fixture();
        f.Set([Entry()]);
        f.Generate();
        f.Set([Entry()],new DateOnly(2027,1,1));
        Assert.Throws<InvalidOperationException>(()=>f.Generate(check:true));
        Assert.Equal("EVIDENCIA_EXPIRADA",Assert.Single(f.Analyze().itens).estado);
        foreach(var path in new[]{f.Input,f.Inventory})
            Assert.Throws<ArgumentException>(()=>ImprovementTechnologyRadar.Generate(f.Root,f.Input,f.Inventory,path));
    }
}
