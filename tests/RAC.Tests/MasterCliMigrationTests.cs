using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterCliMigrationTests
{
    [Fact]
    public async Task Registry_preserves_existing_json_and_generates_unique_concurrent_ids()
    {
        var directory=Path.Combine(Path.GetTempPath(),"rac-mastercli-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try {
            var path=Path.Combine(directory,"improvements.json");
            var legacy=new[] { new Improvement {
                Id="MEL-000001", Type="SOLICITACAO",
                Title="Priorizar tarefas rapidas", Description="Preservar registro legado sem alteracao financeira",
                Origin="chat", Requirement="44.01", CreatedUtc="2026-12-10T21:42:00Z",
                AdditionalFields=new Dictionary<string,JsonElement> {
                    ["campoLegado"]=JsonDocument.Parse("\"preservado\"").RootElement.Clone()
                }
            }};
            File.WriteAllText(path,JsonSerializer.Serialize(legacy,ImprovementRegistry.JsonOptions));
            var original=File.ReadAllBytes(path);
            var preview=ImprovementRegistry.Register(path,"IDEIA","Nova proposta de teste",
                "Executar teste local sem persistencia","testes",dryRun:true);
            Assert.Equal("MEL-000002",preview.Id);
            Assert.Equal(original,File.ReadAllBytes(path));
            var created=await Task.WhenAll(Enumerable.Range(0,4).Select(i=>Task.Run(()=>
                ImprovementRegistry.Register(path,"IDEIA","Nova proposta "+i,
                    "Registrar uma entrada independente e de teste","testes"))));
            Assert.Equal(4,created.Select(e=>e.Id).Distinct().Count());
            var records=ImprovementRegistry.Read(path);
            Assert.Equal(5,records.Length);
            Assert.Equal("MEL-000001",records[0].Id);
            Assert.All(records,record=>Assert.Equal("PROPOSTA",record.Status));
            Assert.Equal("44.01",records[0].Requirement);
            Assert.Equal("preservado",records[0].AdditionalFields!["campoLegado"].GetString());
            Assert.Throws<ArgumentException>(()=>ImprovementRegistry.Register(path,
                "NEGOCIAR","Acao indevida","Executar uma ordem financeira","testes"));
            Assert.Equal(5,ImprovementRegistry.Read(path).Length);
        } finally {Directory.Delete(directory,true);}
    }

    [Fact]
    public void Evidence_validator_detects_missing_documents_duplicate_ids_and_invalid_evidence()
    {
        var directory=Path.Combine(Path.GetTempPath(),"rac-evidence-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try {
            File.WriteAllText(Path.Combine(directory,"RAC-MASTER-PLAN.md"),"Plano");
            File.WriteAllText(Path.Combine(directory,"RAC-MASTER-HISTORICO.md"),"Historico");
            var inventory=Path.Combine(directory,"RAC-MASTER-INVENTARIO.md");
            var items=Enumerable.Range(1,534)
                .Select(i=>$"- [ ] **{i/100+10:D2}.{i%100:D2}** requisito ({i})")
                .ToArray();
            File.WriteAllLines(inventory,items);
            foreach(int i in new[]{6,7,8})
                File.WriteAllText(Path.Combine(directory,$"MVP-1.6.3.{i}-TEST.md"),
                    "2026-12-10 P0 homologacao e testes aprovados.");
            Assert.Equal((534,3),MasterEvidenceValidator.Validate(directory));
            items[4]=items[3];
            File.WriteAllLines(inventory,items);
            Assert.Throws<InvalidDataException>(()=>MasterEvidenceValidator.Validate(directory));
            items[4]="- [ ] **10.04** requisito valido";
            File.WriteAllLines(inventory,items);
            File.WriteAllText(Path.Combine(directory,"MVP-1.6.3.7-TEST.md"),"incompleto");
            Assert.Throws<InvalidDataException>(()=>MasterEvidenceValidator.Validate(directory));
        } finally {Directory.Delete(directory,true);}
    }

    [Fact]
    public void Triage_recognizes_historical_checklists_without_replacing_inventory()
    {
        var directory=Path.Combine(Path.GetTempPath(),"rac-history-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try {
            var registry=Path.Combine(directory,"registry.json");
            var inventory=Path.Combine(directory,"inventory.md");
            File.WriteAllText(inventory,"- [ ] **44.01** Registro permanente de melhorias. ([origem](ETAPA-44-MELHORIA-CONTINUA.md))");
            File.WriteAllText(Path.Combine(directory,"ETAPA-07-ENCERRAMENTO.md"),
                "- [x] **07.03** Recuperacao segura de sessao e memoria.\n");
            File.WriteAllText(registry,JsonSerializer.Serialize(new[] {
                new Improvement { Id="MEL-000001",Title="Revisar recuperacao segura",
                    Description="Recuperacao de sessao e memoria",Requirement="07.03" }
            },ImprovementRegistry.JsonOptions));
            var original=File.ReadAllBytes(registry);
            var report=ImprovementTriage.Analyze(registry,inventory);
            Assert.Equal("VINCULO_VALIDO",Assert.Single(report.resultados).statusTriagem);
            Assert.True(report.resultados[0].revisaoHumanaObrigatoria);
            Assert.Equal(original,File.ReadAllBytes(registry));
        } finally {Directory.Delete(directory,true);}
    }

    [Fact]
    public void Triage_detects_duplicates_invalid_links_and_never_edits_registry()
    {
        var directory=Path.Combine(Path.GetTempPath(),"rac-triage-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try {
            var path=Path.Combine(directory,"proposals.json");
            var inventory=Path.Combine(directory,"inventory.md");
            var output=Path.Combine(directory,"report.json");
            File.WriteAllLines(inventory,[
                "- [ ] **44.01** Registro permanente de ideias e solicitacoes com origem e ID. ([origem](ETAPA-44-MELHORIA-CONTINUA.md))",
                "- [ ] **44.02** Triagem de lacunas e duplicidades contra etapas e codigo existentes. ([origem](ETAPA-44-MELHORIA-CONTINUA.md))",
                "- [ ] **32.02** Identidade, segredos e segregacao de ambientes. ([origem](ETAPA-24-43-PLANO-DIRETOR.md))"
            ]);
            File.WriteAllText(path,JsonSerializer.Serialize(new[]{
                new Improvement{Id="MEL-000001",Title="Registrar ideias e solicitacoes",
                    Description="Registro permanente de ideias com origem e identificador",Requirement="44.01"},
                new Improvement{Id="MEL-000002",Title="Registrar ideias e solicitacoes",
                    Description="Registro permanente de ideias com origem e identificador"},
                new Improvement{Id="MEL-000003",Title="Corrigir contrato externo",
                    Description="Requisito informado que nao existe no inventario",Requirement="99.99"},
                new Improvement{Id="MEL-000004",Title="Nova capacidade isolada",
                    Description="Criar funcionalidade sem correspondencia textual no plano"}
            },ImprovementRegistry.JsonOptions));
            var original=File.ReadAllBytes(path);
            ImprovementTriage.Generate(path,inventory,output);
            var report=ImprovementTriage.Analyze(path,inventory);
            Assert.Equal(4,report.total);
            Assert.Equal("VINCULO_VALIDO",report.resultados[0].statusTriagem);
            Assert.Equal("POSSIVEL_DUPLICIDADE",report.resultados[1].statusTriagem);
            Assert.Contains("MEL-000001",report.resultados[1].registrosRelacionados);
            Assert.Equal("VINCULO_NAO_ENCONTRADO",report.resultados[2].statusTriagem);
            Assert.Equal("SEM_CORRESPONDENCIA",report.resultados[3].statusTriagem);
            Assert.All(report.resultados,r=>Assert.True(r.revisaoHumanaObrigatoria));
            ImprovementTriage.Generate(path,inventory,output,check:true);
            Assert.Equal(original,File.ReadAllBytes(path));
            File.AppendAllText(output,"alterado");
            Assert.Throws<InvalidOperationException>(()=>
                ImprovementTriage.Generate(path,inventory,output,check:true));
        } finally {Directory.Delete(directory,true);}
    }
}
