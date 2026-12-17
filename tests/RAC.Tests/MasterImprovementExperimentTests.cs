using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterImprovementExperimentTests
{
    private sealed class Fixture:IDisposable
    {
        private readonly string root=Path.Combine(Path.GetTempPath(),"rac-exp-"+Guid.NewGuid().ToString("N"));
        public string Registry=>Path.Combine(root,"registry.json");
        public string Inventory=>Path.Combine(root,"inventory.md");
        public string Input=>Path.Combine(root,"input.json");
        public string Output=>Path.Combine(root,"report.json");
        public Fixture()
        {
            Directory.CreateDirectory(root);
            File.WriteAllLines(Inventory,["- [ ] **44.07** Experimentos","- [ ] **44.08** Automacao"]);
            File.WriteAllText(Registry,JsonSerializer.Serialize(new[]{
                new Improvement{Id="MEL-000001",Requirement="44.07",Title="Fixture"}
            }));
            Set([]);
        }
        public void Set(ImprovementExperiments.Experiment[] entries)=>
            File.WriteAllText(Input,JsonSerializer.Serialize(new ImprovementExperiments.Input(1,new(2026,12,17),entries)));
        public ImprovementExperiments.Report Analyze()=>ImprovementExperiments.Analyze(Registry,Inventory,Input);
        public void Generate(bool check=false)=>ImprovementExperiments.Generate(Registry,Inventory,Input,Output,check);
        public void Dispose()=>Directory.Delete(root,true);
    }

    private static ImprovementExperiments.Experiment Plan()=>new("EXP-000001","44.07","MEL-000001",
        "Fixture tecnica","Resultado repetivel","Autor",new(2026,12,10),
        "Repetir amostra congelada","Ambiente local descartavel","Interromper em caso de violacao",
        "Descartar somente copia isolada",new("Diferencas","contagem","MAXIMO",2,1),[],null);
    private static ImprovementExperiments.Run Run(int id,string environment="LABORATORIO",decimal? value=1)=>
        new($"RUN-{id:D6}",environment,new(2026,12,environment=="PAPER"?15:14),"Executor","snapshot-1",
            new string(environment=="PAPER"?'c':'a',64),new string('b',64),"fixture-evidencia-"+id,value,true,false,false);
    private static ImprovementExperiments.Experiment Complete()=>Plan() with {
        execucoes=[Run(1),Run(2,value:2),Run(3,"PAPER")],
        revisao=new("Revisor",new(2026,12,16),"ACEITE_DECLARADO","fixture-revisao",["RUN-000001","RUN-000002","RUN-000003"])
    };

    [Fact]
    public void Empty_and_plan_only_never_invent_evidence()
    {
        using var f=new Fixture();
        f.Generate(); f.Generate(true);
        Assert.Empty(f.Analyze().itens);
        f.Set([Plan()]);
        var item=Assert.Single(f.Analyze().itens);
        Assert.Equal("PLANEJADO",item.estado);
        Assert.False(item.reproducibilidadeDeclarada);
        Assert.False(item.homologadoPaper);
        Assert.Contains("EVIDENCIA_PAPER_PENDENTE",item.pendencias);
        Assert.Throws<InvalidOperationException>(()=>f.Generate(true));
    }

    [Fact]
    public void Complete_declarations_are_only_a_package_for_human_review()
    {
        using var f=new Fixture();
        f.Set([Complete()]);
        f.Generate(); f.Generate(true);
        var report=f.Analyze();
        var item=Assert.Single(report.itens);
        Assert.Equal(1,report.pacotesDeclaradosParaRevisao);
        Assert.Empty(item.pendencias);
        Assert.Equal("PACOTE_DECLARADO_PARA_REVISAO",item.estado);
        Assert.True(item.reproducibilidadeDeclarada);
        Assert.True(item.criterioAtendidoDeclarado);
        Assert.True(item.revisaoIndependenteDeclarada);
        Assert.False(item.evidenciaVerificada);
        Assert.False(item.homologadoPaper);
        Assert.False(item.ativacaoAutorizada);
        Assert.True(item.revisaoHumanaObrigatoria);
    }

    [Theory]
    [InlineData("autor")]
    [InlineData(" EXECUTOR ")]
    public void Author_or_executor_cannot_review_own_work(string reviewer)
    {
        using var f=new Fixture();
        var e=Complete();
        f.Set([e with {revisao=e.revisao! with {revisor=reviewer}}]);
        var item=Assert.Single(f.Analyze().itens);
        Assert.Equal("EVIDENCIAS_PENDENTES",item.estado);
        Assert.False(item.revisaoIndependenteDeclarada);
    }

    [Fact]
    public void Missing_paper_or_stale_review_keeps_package_pending()
    {
        using var f=new Fixture();
        var e=Complete();
        f.Set([e with {execucoes=[Run(1),Run(2)],revisao=e.revisao! with {execucoesRevisadas=["RUN-000001","RUN-000002"]}}]);
        Assert.Contains("EVIDENCIA_PAPER_PENDENTE",Assert.Single(f.Analyze().itens).pendencias);
        f.Set([e with {revisao=e.revisao! with {execucoesRevisadas=["RUN-000001","RUN-000002"]}}]);
        Assert.False(Assert.Single(f.Analyze().itens).revisaoIndependenteDeclarada);
        f.Set([e with {revisao=e.revisao! with {data=new(2026,12,14)}}]);
        Assert.False(Assert.Single(f.Analyze().itens).revisaoIndependenteDeclarada);
    }

    [Fact]
    public void Laboratory_reproductions_require_same_input_and_tolerance()
    {
        using var f=new Fixture();
        var e=Complete();
        foreach(var second in new[]{Run(2) with {hashEntrada=new string('d',64)},Run(2,value:0) with {resultado=-1},Run(2,value:null)})
        {
            f.Set([e with {execucoes=[Run(1),second,Run(3,"PAPER")]}]);
            var item=Assert.Single(f.Analyze().itens);
            Assert.False(item.reproducibilidadeDeclarada);
            Assert.NotEqual("PACOTE_DECLARADO_PARA_REVISAO",item.estado);
        }
    }

    [Fact]
    public void Safety_failure_and_missing_explicit_safety_fields_block()
    {
        using var f=new Fixture();
        var e=Complete();
        foreach(var first in new[]{Run(1) with {ordemEnviada=true},Run(1) with {alteracaoExterna=true},
            Run(1) with {isolamentoDeclarado=false},Run(1) with {ordemEnviada=null}})
        {
            f.Set([e with {execucoes=[first,Run(2),Run(3,"PAPER")]}]);
            var item=Assert.Single(f.Analyze().itens);
            Assert.Equal("BLOQUEADO",item.estado);
            Assert.Contains("INTERROMPER_E_INVESTIGAR_SEGURANCA",item.pendencias);
            Assert.False(item.ativacaoAutorizada);
        }
    }

    [Fact]
    public void Threshold_failure_rejected_review_and_version_drift_block()
    {
        using var f=new Fixture();
        var e=Complete();
        foreach(var candidate in new[]{
            e with {execucoes=[Run(1),Run(2,value:3),Run(3,"PAPER")]},
            e with {execucoes=[Run(1),Run(2),Run(3,"PAPER") with {versao="snapshot-2"}]},
            e with {revisao=e.revisao! with {parecer="REJEITADO"}},
            e with {execucoes=[Run(1),Run(2),Run(3,"PAPER") with {data=new(2026,12,13)}]}
        })
        {
            f.Set([candidate]);
            Assert.Equal("BLOQUEADO",Assert.Single(f.Analyze().itens).estado);
        }
    }

    [Fact]
    public void Minimum_criterion_is_inclusive()
    {
        using var f=new Fixture();
        var e=Complete();
        f.Set([e with {criterio=e.criterio with {comparador="MINIMO",limite=1}}]);
        Assert.True(Assert.Single(f.Analyze().itens).criterioAtendidoDeclarado);
        f.Set([e with {criterio=e.criterio with {comparador="MINIMO",limite=2}}]);
        Assert.Equal("BLOQUEADO",Assert.Single(f.Analyze().itens).estado);
    }

    [Fact]
    public void Invalid_identifiers_environments_and_dates_preserve_previous_output()
    {
        using var f=new Fixture();
        f.Generate();
        var saved=File.ReadAllBytes(f.Output);
        var e=Complete();
        foreach(var entries in new ImprovementExperiments.Experiment[][]{
            [e,e],[e with {requisito="99.99"}],[e with {requisito="44.08"}],
            [e with {execucoes=[Run(1) with {ambiente="TESTNET"}]}],
            [e with {execucoes=[Run(1) with {ambiente="REAL"}]}],
            [e with {execucoes=[Run(1),Run(1)]}],
            [e with {execucoes=[Run(1) with {hashEntrada="invalido"}]}],
            [e with {execucoes=[Run(1) with {data=new(2026,12,18)}]}],
            [e with {planoReversao=""}]
        })
        {
            f.Set(entries);
            Assert.Throws<InvalidDataException>(()=>f.Generate());
            Assert.Equal(saved,File.ReadAllBytes(f.Output));
        }
    }

    [Fact]
    public void Source_files_cannot_be_overwritten_and_unknown_fields_are_not_accepted()
    {
        using var f=new Fixture();
        f.Set([Complete()]);
        foreach(var path in new[]{f.Registry,f.Inventory,f.Input})
        {
            var before=File.ReadAllBytes(path);
            Assert.Throws<ArgumentException>(()=>ImprovementExperiments.Generate(f.Registry,f.Inventory,f.Input,path));
            Assert.Equal(before,File.ReadAllBytes(path));
        }
        File.WriteAllText(f.Input,"{\"schemaVersion\":1,\"dataReferencia\":\"2026-12-17\",\"experimentos\":[],\"ativacaoAutorizada\":true}");
        Assert.Throws<JsonException>(()=>f.Analyze());
    }
}
