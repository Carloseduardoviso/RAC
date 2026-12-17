using System.Text;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

// Port of the existing PowerShell document-generation contracts.
// Does not interpret checkmarks as evidence of implementation or approval.
public static class MasterDocumentGenerator
{
    private static readonly Regex StageFile = new(@"^ETAPA-(\d{2,})-(?:\d{2,}-)?[A-Z]", RegexOptions.Compiled);
    private static readonly Regex Requirement = new(@"^\s*-\s*\[([ xX])\]\s+(\d{2}(?:\.\d{2})+)\s+(.+)$", RegexOptions.Compiled);
    private static readonly Regex HistoryLine = new(
        @"^\s*#{1,6}\s+|^\s*[-*]\s*\[[ xX]\]|^\s*\d+\.\s+|^\s*[-*]\s+.*(?:\b\d{2}\.\d{2}\b|commit|regress|teste|pendente|homolog|aprovad|conclu)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private sealed record RequirementRow(string Id, int Stage, string State, string Description, string File);

    public sealed record Generated(string inventory, string history, int requirements, int documents, int records);
    public static Generated Analyze(string root)
    {
        string docs = Path.Combine(root, "docs");
        if (!Directory.Exists(docs)) throw new DirectoryNotFoundException(docs);
        var rows = new List<RequirementRow>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(docs, "ETAPA-*.md", SearchOption.TopDirectoryOnly)
            .Where(f => IncludedStageFile(Path.GetFileName(f)))
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
        {
            foreach (var line in File.ReadLines(file, Encoding.UTF8))
            {
                var m = Requirement.Match(line);
                if (!m.Success) continue;
                var id = m.Groups[2].Value;
                if (id.StartsWith("08.16.", StringComparison.Ordinal) &&
                    int.TryParse(id[6..], out int minor08) && minor08 < 13) continue;
                if (id.StartsWith("10.", StringComparison.Ordinal) &&
                    int.TryParse(id[3..], out int minor10) && minor10 < 21) continue;
                if (!seen.Add(id)) throw new InvalidDataException("ID duplicado: " + id);
                rows.Add(new RequirementRow(id, int.Parse(id.Split('.')[0]),
                    m.Groups[1].Value, m.Groups[3].Value, Path.GetFileName(file)));
            }
        }
        if (rows.Count < 534) throw new InvalidDataException("Inventario incompleto: " + rows.Count);
        var inventoryLines = new List<string> {
            "# RAC Master Plan - Inventario integrado de expansoes", "",
            "Gerado por tools/Atualizar-RacMasterPlan.ps1. Nao editar manualmente. Ver RAC-MASTER-PLAN.md para dependencias, prioridades e regras.", "",
            $"Total: {rows.Count} subetapas. Status conforme checklist de origem; nao comprova implementacao.", ""
        };
        foreach (var stage in rows.GroupBy(r => r.Stage).OrderBy(g => g.Key))
        {
            inventoryLines.Add($"## Etapa {stage.Key} - {stage.Count()} subetapas");
            inventoryLines.Add("");
            foreach (var item in stage)
                inventoryLines.Add($"- [{item.State}] **{item.Id}** {item.Description} ([origem]({item.File}))");
            inventoryLines.Add("");
        }
        string inventory = string.Join("\n", inventoryLines) + "\n";

        var files = Directory.EnumerateFiles(docs, "*.md", SearchOption.AllDirectories)
            .Where(f => !Path.GetFileName(f).StartsWith("RAC-MASTER-", StringComparison.OrdinalIgnoreCase)
                && !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Any(part => part.Equals("superpowers", StringComparison.OrdinalIgnoreCase)))
            .Concat(Directory.EnumerateFiles(root, "*.md", SearchOption.TopDirectoryOnly))
            // Windows PowerShell Sort-Object groups base names before -SUFFIX and
            // orders .1, .10, .1-SUFFIX. Make that comparison stable across .NET runtimes.
            .OrderBy(f => Path.GetFullPath(f).Replace('-', '~'), StringComparer.OrdinalIgnoreCase).ToArray();

        var historySections = new List<string>();
        int recordCount = 0;
        foreach (var file in files)
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            historySections.Add("## [" + rel + "](../" + rel + ")");
            historySections.Add("");
            int n = 0;
            foreach (var line in File.ReadLines(file, Encoding.UTF8))
            {
                ++n;
                if (!HistoryLine.IsMatch(line)) continue;
                historySections.Add($"- L{n}: {line.Trim()}");
                ++recordCount;
            }
            historySections.Add("");
        }
        var historyLines = new List<string> {
            "# RAC Master Plan - Registro integral de requisitos e evidencias", "",
            "Gerado automaticamente. Checklists e registros documentais nao comprovam estado atual do codigo. IDs repetidos sao referencias, nao novas entregas.",
            $"Documentos: {files.Length}; registros extraidos: {recordCount}.", "", ""
        };
        historyLines.AddRange(historySections);
        string history = string.Join("\n", historyLines) + "\n";
        return new Generated(inventory, history, rows.Count, files.Length, recordCount);
    }
    private static bool IncludedStageFile(string name)
    {
        if (name == "ETAPA-08-16-ORGANIZACAO-DINAMICA.md") return true;
        var match = StageFile.Match(name);
        return match.Success && int.Parse(match.Groups[1].Value) >= 10;
    }

    private static string Normalize(string content) => content.Replace("\r\n", "\n");
    public static void Generate(string root, bool check = false, bool allowWrite = false)
    {
        var result = Analyze(root);
        foreach (var (filename, expected) in new[] {
            ("RAC-MASTER-INVENTARIO.md", result.inventory),
            ("RAC-MASTER-HISTORICO.md", result.history)
        })
        {
            string path = Path.Combine(root, "docs", filename);
            if (check || !allowWrite)
            {
                if (!File.Exists(path)) throw new InvalidOperationException("Documento ausente: " + filename);
                var actual = Normalize(File.ReadAllText(path, Encoding.UTF8));
                if (actual != expected)
                {
                    var aLines = actual.Split('\n');
                    var eLines = expected.Split('\n');
                    int line = 0;
                    while (line < aLines.Length && line < eLines.Length && aLines[line] == eLines[line]) ++line;
                    throw new InvalidOperationException($"Documento divergente: {filename}; linha {line + 1}; atual={((line < aLines.Length) ? aLines[line] : "<fim>")}; CSharp={((line < eLines.Length) ? eLines[line] : "<fim>")}; totais={aLines.Length}/{eLines.Length}");
                }
            }
            else ImprovementRegistry.WriteAtomically(path, expected);
        }
    }
}
