using System.Text;
using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterDependencyInventoryTests
{
    private static MemoryStream Json(string value) => new(Encoding.UTF8.GetBytes(value));

    [Fact]
    public void ReportsResolvedPackagesOnlyAndDoesNotExposeSourceOrPath()
    {
        var hash = Convert.ToBase64String(new byte[64]);
        using var source = Json("""
            {"version":4,"project":{"restore":{"projectName":"Synthetic","sources":{"https://secret.example/token":{}}},"frameworks":{"net10.0":{"dependencies":{"Direct.Package":{"target":"Package"}}}}},"libraries":{"Direct.Package/1.2.3":{"type":"package","sha512":"HASH","path":"private/path"},"Other.Package/2.0.0":{"type":"package","sha512":"invalid"},"ProjectRef/1.0.0":{"type":"project"}}}
            """.Replace("HASH", hash));
        var rows = MasterDependencyInventory.ReadPackages("Synthetic", source);
        Assert.Equal(2, rows.Length);
        Assert.True(rows[0].direta);
        Assert.True(rows[0].sha512DeclaradoValido);
        Assert.False(rows[1].direta);
        Assert.False(rows[1].sha512DeclaradoValido);
        var json = JsonSerializer.Serialize(rows);
        Assert.DoesNotContain("secret", json);
        Assert.DoesNotContain("private/path", json);
    }

    [Theory]
    [InlineData("Other/1.0.0","OTHER/1.0.0")]
    [InlineData("Other/1.0.0","../secret/1.0.0")]
    public void RejectsConflictingOrInvalidPackageIdentity(string first, string second)
    {
        using var source = Json("""{"version":3,"project":{"restore":{"projectName":"Synthetic"},"frameworks":{}},"libraries":{"FIRST":{"type":"package"},"SECOND":{"type":"package"}}}"""
            .Replace("FIRST", first).Replace("SECOND", second));
        Assert.Throws<InvalidDataException>(() => MasterDependencyInventory.ReadPackages("Synthetic", source));
    }

    [Fact]
    public void RejectsWrongProjectAndOversizedMetadata()
    {
        using var wrong = Json("""{"version":4,"project":{"restore":{"projectName":"Wrong"},"frameworks":{}},"libraries":{}}""");
        Assert.Throws<InvalidDataException>(() => MasterDependencyInventory.ReadPackages("Synthetic", wrong));
        using var large = new MemoryStream(new byte[1_048_577]);
        Assert.Throws<InvalidDataException>(() => MasterDependencyInventory.ReadPackages("Synthetic", large));
    }

    [Fact]
    public void MissingProjectsAndMetadataAreExplicitAndNeverAuthorizeAnything()
    {
        var root = Path.Combine(Path.GetTempPath(), "rac-inventory-" + Guid.NewGuid().ToString("N"));
        var project = Path.Combine(root, "src", "RAC.Api");
        Directory.CreateDirectory(project);
        try
        {
            File.WriteAllText(Path.Combine(project, "RAC.Api.csproj"), "<Project/>");
            var result = MasterDependencyInventory.Inspect(root);
            Assert.Equal("METADADOS_AUSENTES", result.projetos[0].estado);
            Assert.Contains(result.projetos, p => p.estado == "PROJETO_AUSENTE");
            Assert.False(result.metadadosLocaisDisponiveis);
            Assert.False(result.atualidadeVerificada);
            Assert.False(result.integridadePacotesVerificada);
            Assert.False(result.vulnerabilidadesVerificadas);
            Assert.False(result.implantacaoAutorizada);
            Assert.False(result.operacaoFinanceiraAutorizada);
            Directory.CreateDirectory(Path.Combine(project, "obj"));
            File.WriteAllText(Path.Combine(project, "obj", "project.assets.json"), "invalid json");
            Assert.Equal("METADADOS_INVALIDOS", MasterDependencyInventory.Inspect(root).projetos[0].estado);
            File.WriteAllText(Path.Combine(project, "obj", "project.assets.json"), """{"version":4,"project":{"restore":{"projectName":"Wrong"},"frameworks":{}},"libraries":{}}""");
            Assert.Equal("METADADOS_INVALIDOS", MasterDependencyInventory.Inspect(root).projetos[0].estado);
            File.WriteAllText(Path.Combine(project, "obj", "project.assets.json"), """{"version":4,"version":3,"project":{"restore":{"projectName":"RAC.Api"},"frameworks":{}},"libraries":{}}""");
            Assert.Equal("METADADOS_INVALIDOS", MasterDependencyInventory.Inspect(root).projetos[0].estado);
        }
        finally { Directory.Delete(root, true); }
    }
}
