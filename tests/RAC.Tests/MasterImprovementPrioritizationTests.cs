using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterImprovementPrioritizationTests
{
    private sealed class Fixture:IDisposable
    {
        public string Root {get;}=Path.Combine(Path.GetTempPath(),"rac-priority-"+Guid.NewGuid().ToString("N"));
        public string Registry=>Path.Combine(Root,"registry.json");
        public string Evidence=>Path.Combine(Root,"evidence.json");
        public string Plan=>Path.Combine(Root,"plan.json");
        public string Inventory=>Path.Combine(Root,"inventory.md");
        public string Output=>Path.Combine(Root,"report.json");
        public Fixture()
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(Registry,JsonSerializer.Serialize(Enumerable.Range(1,3).Select(i=>
                new Improvement{Id=$"MEL-{i:D6}",Title="Melhoria "+i,Description="Descricao",Status="PROPOSTA",Requirement="44.03"})));
            File.WriteAllText(Inventory,"- [x] **44.03** Avaliacao\n- [ ] **44.04** Priorizacao\n");
            SetEvidence(false);
            SetPlan([]);
        }
        public void SetEvidence(bool favorable)
        {
            string[] criteria=["BENEFICIO","CUSTO_TOTAL","RISCO","VIABILIDADE","LICENCIAMENTO","SEGURANCA","CAPACIDADE","NAO_IMPLEMENTAR"];
            var entries=favorable?Enumerable.Range(1,3).Select(i=>new ImprovementAssessment.ProposalEvidence(
                $"MEL-{i:D6}",criteria.Select(c=>new ImprovementAssessment.DeclaredOpinion(c,"FAVORAVEL","Parecer","Referencia")).ToArray())).ToArray():[];
            File.WriteAllText(Evidence,JsonSerializer.Serialize(new ImprovementAssessment.EvidenceFile(1,entries)));
        }
        public void SetPlan(ImprovementPrioritization.DeclaredPlan[] plans)=>
            File.WriteAllText(Plan,JsonSerializer.Serialize(new ImprovementPrioritization.PlanFile(1,plans)));
        public ImprovementPrioritization.PriorityReport Analyze()=>ImprovementPrioritization.Analyze(Registry,Evidence,Plan,Inventory);
        public void Generate(bool check=false)=>ImprovementPrioritization.Generate(Registry,Evidence,Plan,Inventory,Output,check);
        public void Dispose()=>Directory.Delete(Root,true);
    }
    private static ImprovementPrioritization.DeclaredPlan Plan(int id,string priority,string[] deps)=>
        new($"MEL-{id:D6}",priority,"Motivo declarado","Revisor",2m,"Estimativa documentada",deps,"Teste verificavel","Referencia de aceite");

    [Fact]
    public void Missing_data_does_not_invent_priority_estimate_or_approval()
    {
        using var f=new Fixture();
        var reg=File.ReadAllBytes(f.Registry);
        var ev=File.ReadAllBytes(f.Evidence);
        var plan=File.ReadAllBytes(f.Plan);
        f.Generate(); f.Generate(check:true);
        var report=f.Analyze();
        Assert.Equal(3,report.semPrioridade);
        Assert.All(report.propostas,p=>{
            Assert.Null(p.estimativaHoras);
            Assert.Equal("AVALIACAO_PENDENTE_OU_RESTRITA",p.estadoPlanejamento);
            Assert.Contains("DECLARAR_DEPENDENCIAS",p.pendencias);
            Assert.True(p.revisaoHumanaObrigatoria);
            Assert.False(p.aprovado);
        });
        Assert.Equal(reg,File.ReadAllBytes(f.Registry));
        Assert.Equal(ev,File.ReadAllBytes(f.Evidence));
        Assert.Equal(plan,File.ReadAllBytes(f.Plan));
    }

    [Fact]
    public void Dependencies_override_priority_and_checklist_is_not_approval()
    {
        using var f=new Fixture();
        f.SetEvidence(true);
        f.SetPlan([Plan(1,"P0",["MEL-000002"]),Plan(2,"P6",[]),Plan(3,"P1",["44.03"])]);
        var report=f.Analyze();
        Assert.Equal(new[]{"MEL-000003","MEL-000002","MEL-000001"},report.propostas.Select(p=>p.id));
        Assert.Equal(1,report.paraRevisaoHumana);
        Assert.Equal("VALIDACAO_HUMANA_PENDENTE",Assert.Single(report.propostas[0].dependencias).estado);
        Assert.Contains("VALIDAR_DEPENDENCIAS",report.propostas[2].pendencias);
        Assert.All(report.propostas,p=>Assert.False(p.aprovado));
    }

    [Fact]
    public void Fresh_assessment_overrides_even_a_complete_declared_plan()
    {
        using var f=new Fixture();
        f.SetEvidence(true);
        f.SetPlan([Plan(1,"P3",[])]);
        Assert.Equal("PRONTA_PARA_REVISAO_HUMANA",f.Analyze().propostas[0].estadoPlanejamento);
        f.Generate();
        f.SetEvidence(false);
        Assert.Equal("AVALIACAO_PENDENTE_OU_RESTRITA",f.Analyze().propostas[0].estadoPlanejamento);
        Assert.Throws<InvalidOperationException>(()=>f.Generate(check:true));
    }

    [Fact]
    public void Invalid_plans_and_cycles_fail_without_overwriting_previous_report()
    {
        using var f=new Fixture();
        f.Generate();
        var original=File.ReadAllBytes(f.Output);
        foreach(var invalid in new ImprovementPrioritization.DeclaredPlan[][]{
            [Plan(1,"P7",[])],[Plan(1,"P0",["MEL-000001"])],
            [Plan(1,"P0",["99.99"])],[Plan(1,"P0",["44.03","44.03"])],
            [Plan(1,"P0",["MEL-000002"]),Plan(2,"P1",["MEL-000001"])],
            [Plan(1,"P0",[]),Plan(1,"P1",[])],[Plan(9,"P0",[])],
            [Plan(1,"P0",[]) with {estimativaHoras=0}]
        })
        {
            f.SetPlan(invalid);
            Assert.Throws<InvalidDataException>(()=>f.Generate());
            Assert.Equal(original,File.ReadAllBytes(f.Output));
        }
    }

    [Fact]
    public void Unknown_canonical_requirement_or_changed_proposal_status_blocks_review_readiness()
    {
        using var f=new Fixture();
        f.SetEvidence(true);
        f.SetPlan([Plan(1,"P0",[])]);
        File.WriteAllText(f.Registry,File.ReadAllText(f.Registry).Replace("44.03","99.99").Replace("PROPOSTA","REJEITADA"));
        var item=f.Analyze().propostas[0];
        Assert.Equal("PLANEJAMENTO_PENDENTE",item.estadoPlanejamento);
        Assert.Contains("VINCULAR_REQUISITO_CANONICO",item.pendencias);
        Assert.Contains("REVISAR_STATUS_PROPOSTA",item.pendencias);
        Assert.False(item.aprovado);
    }

    [Fact]
    public void Derived_report_cannot_overwrite_input_sources()
    {
        using var f=new Fixture();
        foreach(var path in new[]{f.Registry,f.Evidence,f.Plan,f.Inventory})
            Assert.Throws<ArgumentException>(()=>ImprovementPrioritization.Generate(f.Registry,f.Evidence,f.Plan,f.Inventory,path));
    }
}
