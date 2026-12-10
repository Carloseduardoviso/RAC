using System.Text.RegularExpressions;

namespace RAC.MasterCli;

public static class MasterEvidenceValidator
{
    static readonly Regex ItemPattern = new(
        @"^- \[[ xX]\] \*\*(\d{2}(?:\.\d{2})+)\*\*",
        RegexOptions.Compiled);
    static readonly Regex EvidencePattern = new(
        @"^MVP-1\.6\.3\.[678]-.*\.md$",RegexOptions.Compiled|RegexOptions.IgnoreCase);
    public static (int ids, int evidence) Validate(string docs)
    {
        foreach (var file in new[]{"RAC-MASTER-INVENTARIO.md","RAC-MASTER-PLAN.md","RAC-MASTER-HISTORICO.md"})
            if (!File.Exists(Path.Combine(docs,file)))
                throw new FileNotFoundException("Documento mestre ausente: "+file);
        var ids = File.ReadLines(Path.Combine(docs,"RAC-MASTER-INVENTARIO.md"))
            .Select(line=>ItemPattern.Match(line))
            .Where(match=>match.Success)
            .Select(match=>match.Groups[1].Value)
            .ToArray();
        if(ids.Length<534 || ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length)
            throw new InvalidDataException("Inventario incompleto ou com IDs repetidos.");
        var evidence = Directory.EnumerateFiles(docs,"MVP-1.6.3.*.md")
            .Where(path=>EvidencePattern.IsMatch(Path.GetFileName(path))).ToArray();
        foreach(var file in evidence)
        {
            var content=File.ReadAllText(file);
            if(!content.Contains("2026-12-10",StringComparison.Ordinal)
                || !content.Contains("P0",StringComparison.Ordinal)
                || !Regex.IsMatch(content,@"teste|validac|homolog",RegexOptions.IgnoreCase))
                throw new InvalidDataException("Evidencia incompleta: "+Path.GetFileName(file));
        }
        if(evidence.Length!=3)
            throw new InvalidDataException("Conjunto de evidencias esperado incompleto.");
        return(ids.Length,evidence.Length);
    }
}
