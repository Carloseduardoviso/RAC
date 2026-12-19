using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterDependencyCoverageTests
{
    private static void Write(string root, string relative, string content)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public void NewSolutionAndAuxiliaryProjectsCannotDisappearFromInventory()
    {
        var root = Path.Combine(Path.GetTempPath(), "rac-coverage-" + Guid.NewGuid().ToString("N"));
        try
        {
            Write(root, "RAC.slnx", """<Solution><Project Path="src/New/New.csproj"/><Project Path="src/Missing/Missing.csproj"/></Solution>""");
            Write(root, "src/New/New.csproj", "<Project/>");
            Write(root, "tools/extra/nested/Aux.csproj", "<Project/>");
            Write(root, "tests/obj/Generated.csproj", "<Project/>");
            var report = MasterDependencyInventory.Inspect(root);
            Assert.True(report.coberturaProjetosVerificada);
            Assert.Contains(report.projetos, x => x.arquivoProjeto == "src/New/New.csproj" && x.naSolucao && x.estado == "METADADOS_AUSENTES");
            Assert.Contains(report.projetos, x => x.arquivoProjeto == "src/Missing/Missing.csproj" && x.naSolucao && x.estado == "PROJETO_AUSENTE");
            Assert.Contains(report.projetos, x => x.arquivoProjeto == "tools/extra/nested/Aux.csproj" && !x.naSolucao);
            Assert.DoesNotContain(report.projetos, x => x.arquivoProjeto.EndsWith("Generated.csproj", StringComparison.Ordinal));
            Assert.False(report.metadadosLocaisDisponiveis);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void InvalidSolutionPathsAndUnsupportedProjectsAreNotSilentlyAccepted()
    {
        var root = Path.Combine(Path.GetTempPath(), "rac-coverage-" + Guid.NewGuid().ToString("N"));
        try
        {
            Write(root, "RAC.slnx", """<Solution><Project Path="../outside.csproj"/><Project Path="C:/external.csproj"/></Solution>""");
            Write(root, "src/New/New.csproj", "<Project/>");
            Write(root, "tests/FSharp/Test.fsproj", "<Project/>");
            Directory.CreateDirectory(Path.Combine(root, "tools"));
            var report = MasterDependencyInventory.Inspect(root);
            Assert.False(report.coberturaProjetosVerificada);
            Assert.False(report.metadadosLocaisDisponiveis);
            Assert.DoesNotContain(report.projetos, x => x.arquivoProjeto.Contains("outside") || x.arquivoProjeto.Contains("external"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void ProjectsSharingDefaultAssetsDirectoryAreAmbiguous()
    {
        var root = Path.Combine(Path.GetTempPath(), "rac-coverage-" + Guid.NewGuid().ToString("N"));
        try
        {
            Write(root, "RAC.slnx", """<Solution><Project Path="src/Shared/A.csproj"/></Solution>""");
            Write(root, "src/Shared/A.csproj", "<Project/>");
            Write(root, "src/Shared/B.csproj", "<Project/>");
            Directory.CreateDirectory(Path.Combine(root, "tests"));
            Directory.CreateDirectory(Path.Combine(root, "tools"));
            var report = MasterDependencyInventory.Inspect(root);
            Assert.Equal(2, report.projetos.Count(x => x.projeto == "src/Shared" && x.estado == "METADADOS_AMBIGUOS"));
            Assert.False(report.metadadosLocaisDisponiveis);
        }
        finally { Directory.Delete(root, true); }
    }
}
