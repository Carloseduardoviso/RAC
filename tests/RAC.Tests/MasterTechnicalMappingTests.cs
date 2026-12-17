using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterTechnicalMappingTests
{
    [Fact]
    public void Triage_links_verified_paths_for_explicit_and_suggested_requirements()
    {
        string root=Path.Combine(Path.GetTempPath(),"rac-triage-map-"+Guid.NewGuid().ToString("N"));
        string docs=Path.Combine(root,"docs");
        Directory.CreateDirectory(docs);
        Directory.CreateDirectory(Path.Combine(root,"tools"));
        Directory.CreateDirectory(Path.Combine(root,"tests"));
        try
        {
            string inventory=Path.Combine(docs,"RAC-MASTER-INVENTARIO.md");
            string registry=Path.Combine(docs,"registry.json");
            string output=Path.Combine(docs,"report.json");
            string mapping=Path.Combine(docs,"RAC-MASTER-MAPEAMENTO-TECNICO.json");
            File.WriteAllText(inventory,"- [ ] **44.01** Registro permanente de ideias e solicitacoes.\n"
                +"- [ ] **44.02** Triagem de lacunas e duplicidades.\n");
            File.WriteAllText(Path.Combine(root,"tools","Registry.cs"),"class Registry {}");
            File.WriteAllText(Path.Combine(root,"tests","RegistryTests.cs"),"class RegistryTests {}");
            string Build(string id,string test) => JsonSerializer.Serialize(new {
                schemaVersion=1,politica="Apenas caminhos",
                mapeamentos=new[] {new {id,codigo=new[]{"tools/Registry.cs"},testes=new[]{test},limites="Revisao humana pendente."}}
            });
            File.WriteAllText(mapping,Build("44.01","tests/RegistryTests.cs"));
            File.WriteAllText(registry,JsonSerializer.Serialize(new[]{
                new Improvement{Id="MEL-000001",Title="Revisar contrato",Description="Revisao de contrato",Requirement="44.01"},
                new Improvement{Id="MEL-000002",Title="Registro permanente de ideias",Description="Registro permanente de ideias e solicitacoes"},
                new Improvement{Id="MEL-000003",Title="Novo contexto",Description="Avaliar contexto isolado",Requirement="44.02"}
            },ImprovementRegistry.JsonOptions));
            var original=File.ReadAllBytes(registry);
            var report=ImprovementTriage.Analyze(registry,inventory);
            Assert.Equal(2,report.schemaVersion);
            Assert.Equal("VINCULO_VALIDO",report.resultados[0].statusTriagem);
            Assert.Equal("POSSIVEL_DUPLICIDADE",report.resultados[1].statusTriagem);
            foreach(var item in report.resultados.Take(2))
            {
                var hint=Assert.Single(item.referenciasTecnicas);
                Assert.Equal("44.01",hint.requisito);
                Assert.Equal("tools/Registry.cs",Assert.Single(hint.codigo));
                Assert.Equal("tests/RegistryTests.cs",Assert.Single(hint.testes));
                Assert.Equal("Revisao humana pendente.",hint.limites);
                Assert.True(hint.revisaoHumanaObrigatoria);
            }
            Assert.Empty(report.resultados[2].referenciasTecnicas);
            ImprovementTriage.Generate(registry,inventory,output);
            ImprovementTriage.Generate(registry,inventory,output,check:true);
            var existing=File.ReadAllBytes(output);
            File.WriteAllText(mapping,Build("44.01","tests/MissingTests.cs"));
            Assert.Throws<InvalidDataException>(()=>ImprovementTriage.Generate(registry,inventory,output));
            Assert.Equal(existing,File.ReadAllBytes(output));
            File.WriteAllText(mapping,Build("99.99","tests/RegistryTests.cs"));
            Assert.Throws<InvalidDataException>(()=>ImprovementTriage.Analyze(registry,inventory));
            File.WriteAllText(mapping,Build("44.01","tests/../RegistryTests.cs"));
            Assert.Throws<InvalidDataException>(()=>ImprovementTriage.Analyze(registry,inventory));
            Assert.Equal(original,File.ReadAllBytes(registry));
        }
        finally { Directory.Delete(root,true); }
    }

    [Fact]
    public void Technical_mapping_requires_existing_source_and_test_without_claiming_homologation()
    {
        string root=Path.Combine(Path.GetTempPath(),"rac-map-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"docs"));
        Directory.CreateDirectory(Path.Combine(root,"tools"));
        Directory.CreateDirectory(Path.Combine(root,"tests"));
        try
        {
            File.WriteAllText(Path.Combine(root,"docs","SOURCE.md"),"Origem.");
            File.WriteAllText(Path.Combine(root,"tools","Example.cs"),"class Example {}");
            File.WriteAllText(Path.Combine(root,"tests","ExampleTests.cs"),"class ExampleTests {}");
            File.WriteAllLines(Path.Combine(root,"docs","RAC-MASTER-INVENTARIO.md"),[
                "- [x] **44.01** Registrar melhoria ([origem](SOURCE.md))",
                "- [ ] **44.02** Triar melhoria ([origem](SOURCE.md))"
            ]);
            string mapping=Path.Combine(root,"docs","RAC-MASTER-MAPEAMENTO-TECNICO.json");
            string Build(string id,string test) => JsonSerializer.Serialize(new {
                schemaVersion=1,
                politica="Apenas pistas",
                mapeamentos=new[] {new {id,codigo=new[]{"tools/Example.cs"},testes=new[]{test},limites="Revisao humana ainda pendente."}}
            });
            File.WriteAllText(mapping,Build("44.01","tests/ExampleTests.cs"));
            var report=MasterAudit.Analyze(root);
            Assert.Equal(1,report.resumo.comCodigoETesteMapeados);
            Assert.Equal(0,report.resumo.comprovadosHomologados);
            Assert.Equal("CODIGO_E_TESTE_MAPEADOS_REVISAR",report.requisitos[0].classificacao);
            Assert.Contains(report.requisitos[0].evidencias,e=>e.tipo=="CODIGO_MAPEADO");
            Assert.Contains(report.requisitos[0].evidencias,e=>e.tipo=="TESTE_MAPEADO");
            Assert.True(report.requisitos[0].requerRevisaoHumana);
            Assert.Equal("NAO_MARCADO",report.requisitos[1].checklist);
            File.WriteAllText(mapping,Build("44.01","tests/MissingTests.cs"));
            Assert.Throws<InvalidDataException>(()=>MasterAudit.Analyze(root));
            File.WriteAllText(mapping,Build("99.99","tests/ExampleTests.cs"));
            Assert.Throws<InvalidDataException>(()=>MasterAudit.Analyze(root));
            File.WriteAllText(mapping,Build("44.01","tests/../ExampleTests.cs"));
            Assert.Throws<InvalidDataException>(()=>MasterAudit.Analyze(root));
        }
        finally
        {
            Directory.Delete(root,true);
        }
    }
}
