using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterTechnicalMappingTests
{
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
