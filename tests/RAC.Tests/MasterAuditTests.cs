using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterAuditTests
{
    [Fact]
    public void Audit_requires_review_even_for_checked_and_code_referenced_items()
    {
        string root=Path.Combine(Path.GetTempPath(),"rac-audit-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"docs"));
        Directory.CreateDirectory(Path.Combine(root,"src"));
        try {
            File.WriteAllText(Path.Combine(root,"RAC.slnx"),"<Solution />");
            File.WriteAllText(Path.Combine(root,"docs","SOURCE.md"),"Plano.");
            File.WriteAllText(Path.Combine(root,"src","Example.cs"),"// referencia explicita a 44.02 (nao prova implementacao)\nclass Example {}");
            File.WriteAllLines(Path.Combine(root,"docs","RAC-MASTER-INVENTARIO.md"),[
                "- [x] **44.01** Registro implementado em src/Example.cs ([origem](SOURCE.md))",
                "- [ ] **44.02** Triagem sem referencia direta ([origem](SOURCE.md))"
            ]);
            var report=MasterAudit.Analyze(root);
            Assert.Equal(2,report.resumo.total);
            Assert.Equal(1,report.resumo.checklistMarcado);
            Assert.Equal(1,report.resumo.comReferenciasDeCodigo);
            Assert.Equal(0,report.resumo.comprovadosHomologados);
            Assert.All(report.requisitos,item=>Assert.True(item.requerRevisaoHumana));
            Assert.Equal("CODIGO_REFERENCIADO_REVISAR",report.requisitos[0].classificacao);
            Assert.Equal("MENCAO_CODIGO_REVISAR",report.requisitos[1].classificacao);
            Assert.Equal(1,report.resumo.comMencoesIdEmCodigo);
            string output=Path.Combine(root,"docs","audit.json");
            MasterAudit.Generate(root,output);
            Assert.DoesNotContain("\r",File.ReadAllText(output));
            string before=File.ReadAllText(output);
            string after=MasterAudit.Serialize(MasterAudit.Analyze(root));
            Assert.Equal(before,after);
            MasterAudit.Generate(root,output,check:true);
            File.AppendAllText(output,"invalido");
            Assert.Throws<InvalidOperationException>(()=>MasterAudit.Generate(root,output,check:true));
        } finally {Directory.Delete(root,true);}
    }

    [Fact]
    public void Audit_maps_backup_scripts_as_evidence_without_executing_or_approving_them()
    {
        var root=Directory.CreateTempSubdirectory("rac-audit-script-");
        try {
            foreach(var folder in new[]{"docs","src","tools","tests"}) root.CreateSubdirectory(folder);
            File.WriteAllText(Path.Combine(root.FullName,"docs","RAC-MASTER-INVENTARIO.md"),
                "- [ ] **32.04** Backup ([origem](SOURCE.md))");
            File.WriteAllText(Path.Combine(root.FullName,"docs","SOURCE.md"),"Plano.");
            foreach(var path in new[]{"tools/backup.ps1","tools/crypto.psm1","src/unsafe.ps1","tools/unsafe.exe","tests/BackupTests.cs"})
                File.WriteAllText(Path.Combine(root.FullName,path),"synthetic");
            void Map(params string[] sources) => File.WriteAllText(
                Path.Combine(root.FullName,"docs","RAC-MASTER-MAPEAMENTO-TECNICO.json"),
                System.Text.Json.JsonSerializer.Serialize(new MasterAudit.TechnicalMappingFile(1,"consultivo",
                    [new("32.04",sources,["tests/BackupTests.cs"],"Revisao humana")])));
            Map("tools/backup.ps1","tools/crypto.psm1");
            var report=MasterAudit.Analyze(root.FullName);
            Assert.Equal(1,report.resumo.comCodigoETesteMapeados);
            Assert.Equal(0,report.resumo.comprovadosHomologados);
            Assert.True(Assert.Single(report.requisitos).requerRevisaoHumana);
            foreach(var invalid in new[]{"tools/unsafe.exe","src/unsafe.ps1","tools/../src/unsafe.ps1","tools/missing.ps1"})
            {
                Map(invalid);
                Assert.Throws<InvalidDataException>(()=>MasterAudit.Analyze(root.FullName));
            }
        } finally {root.Delete(true);}
    }

    [Fact]
    public void Audit_rejects_duplicate_ids_and_missing_inventory()
    {
        string root=Path.Combine(Path.GetTempPath(),"rac-audit-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"docs"));
        try {
            Assert.Throws<FileNotFoundException>(()=>MasterAudit.Analyze(root));
            File.WriteAllLines(Path.Combine(root,"docs","RAC-MASTER-INVENTARIO.md"),[
                "- [ ] **44.01** Exemplo um ([origem](SOURCE.md))",
                "- [x] **44.01** Exemplo dois ([origem](SOURCE.md))"
            ]);
            Assert.Throws<InvalidDataException>(()=>MasterAudit.Analyze(root));
        } finally {Directory.Delete(root,true);}
    }
}
