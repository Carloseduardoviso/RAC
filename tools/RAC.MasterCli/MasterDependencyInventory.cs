using System.Text.Json;

namespace RAC.MasterCli;

// Consultative inventory of cached NuGet restore metadata, not an SBOM attestation.
public static class MasterDependencyInventory
{
    private static readonly string[] Projects =
        ["src/RAC.Api", "src/RAC.Application", "src/RAC.Domain", "src/RAC.HistoryResearch",
         "src/RAC.Infrastructure", "src/RAC.Web", "tests/RAC.Tests", "tools/RAC.AdminSetup",
         "tools/RAC.BinanceSetup", "tools/RAC.MasterCli", "tools/RAC.TestnetSetup"];

    public sealed record Package(string nome, string versao, bool direta, bool sha512DeclaradoValido);
    public sealed record Project(string projeto, string arquivoProjeto, bool naSolucao, string estado, Package[] pacotes);
    public sealed record Report(string modo, bool metadadosLocaisDisponiveis, bool coberturaProjetosVerificada,
        bool atualidadeVerificada, bool integridadePacotesVerificada, bool vulnerabilidadesVerificadas,
        bool implantacaoAutorizada, bool operacaoFinanceiraAutorizada, Project[] projetos);

    public static Report Inspect(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        root = Path.GetFullPath(root);
        var coverage = MasterProjectCoverage.Discover(root, Projects.Select(x => x + "/" + x[(x.LastIndexOf('/') + 1)..] + ".csproj"));
        var counts = coverage.Paths.GroupBy(x => x[..x.LastIndexOf('/')], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var rows = coverage.Paths.Select(projectFile =>
        {
            var relative = projectFile[..projectFile.LastIndexOf('/')];
            var name = Path.GetFileNameWithoutExtension(projectFile);
            Project Row(string state, Package[] packages) =>
                new(relative, projectFile, coverage.SolutionPaths.Contains(projectFile), state, packages);
            var path = relative + "/obj/project.assets.json";
            try
            {
                if (!MasterProjectCoverage.IsSafeFile(root, projectFile))
                    return Row("PROJETO_AUSENTE", []);
                if (counts[relative] > 1) return Row("METADADOS_AMBIGUOS", []);
                if (!MasterProjectCoverage.IsSafeFile(root, path))
                    return Row("METADADOS_AUSENTES", []);
                using var stream = File.Open(Path.Combine(root, path), FileMode.Open, FileAccess.Read, FileShare.Read);
                return Row("METADADOS_LOCAIS", ReadPackages(name, stream));
            }
            catch (Exception error) when (error is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or InvalidOperationException or KeyNotFoundException or FormatException)
            {
                return Row("METADADOS_INVALIDOS", []);
            }
        }).ToArray();
        return new("INVENTARIO_NUGET_LOCAL_CONSULTIVO",
            coverage.Complete && rows.All(x => x.estado == "METADADOS_LOCAIS"), coverage.Complete,
            false, false, false, false, false, rows);
    }

    public static Package[] ReadPackages(string expectedProject, Stream stream)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedProject);
        ReadOnlyMemory<byte> bytes = ImprovementBoundedFile.Read(stream);
        if (bytes.Span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) bytes = bytes[3..];
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 64, AllowDuplicateProperties = false });
        var root = document.RootElement;
        if (root.GetProperty("version").GetInt32() is not (3 or 4))
            throw new InvalidDataException("Versao de metadados NuGet nao reconhecida.");
        var project = root.GetProperty("project");
        if (project.GetProperty("restore").GetProperty("projectName").GetString() != expectedProject)
            throw new InvalidDataException("Identidade de projeto divergente.");
        var direct = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var framework in project.GetProperty("frameworks").EnumerateObject())
            if (framework.Value.TryGetProperty("dependencies", out var dependencies))
                foreach (var dependency in dependencies.EnumerateObject())
                    if (dependency.Value.TryGetProperty("target", out var target) && target.GetString() == "Package")
                        direct.Add(dependency.Name);

        var packages = new List<Package>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var library in root.GetProperty("libraries").EnumerateObject())
        {
            if (library.Value.GetProperty("type").GetString() != "package") continue;
            var parts = library.Name.Split('/');
            if (parts.Length != 2 || !ValidToken(parts[0], false) || !ValidToken(parts[1], true) || !keys.Add(library.Name))
                throw new InvalidDataException("Identificador de pacote invalido ou duplicado.");
            var hash = library.Value.TryGetProperty("sha512", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
            packages.Add(new(parts[0], parts[1], direct.Contains(parts[0]), ValidHash(hash)));
        }
        return packages.OrderBy(x => x.nome, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.versao, StringComparer.Ordinal).ToArray();
    }

    private static bool ValidToken(string value, bool version) =>
        value.Length is > 0 and <= 128 && char.IsAsciiLetterOrDigit(value[0]) &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' || (version && c == '+'));

    private static bool ValidHash(string? value)
    {
        if (value is null || value.Length != 88) return false;
        Span<byte> bytes = stackalloc byte[64];
        return Convert.TryFromBase64String(value, bytes, out var length) && length == 64 &&
            Convert.ToBase64String(bytes) == value;
    }
}
