using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

public static class ImprovementTriage
{
    static readonly Regex Canonical = new(
        @"^- \[[ xX]\] \*\*(\d{2}(?:\.\d{2})+)\*\* (.*?)(?: \(\[origem\]|$)",
        RegexOptions.Compiled);
    static readonly Regex Words = new("[a-z0-9]{4,}",RegexOptions.Compiled);
    static readonly HashSet<string> Stop = new(
        ["para","como","sem","com","uma","por","que","das","dos","nos","nas",
         "the","and","sobre","etapa","rac","melhoria","melhorias","nova","novas"],
        StringComparer.Ordinal);

    public static TriageReport Analyze(string registry, string inventory)
    {
        if(!File.Exists(registry)||!File.Exists(inventory))
            throw new FileNotFoundException("Registro ou inventario ausente.");
        var entries = ImprovementRegistry.Read(registry);
        var canon=new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach(string line in File.ReadLines(inventory)) {
            var match=Canonical.Match(line);
            if(match.Success) {
                if(!canon.TryAdd(match.Groups[1].Value,match.Groups[2].Value))
                    throw new InvalidDataException("ID canonico repetido.");
            }
        }
        var items=new List<TriageItem>();
        foreach(var entry in entries) {
            if(string.IsNullOrWhiteSpace(entry.Id)||string.IsNullOrWhiteSpace(entry.Title)
                ||string.IsNullOrWhiteSpace(entry.Description))
                throw new InvalidDataException("Proposta incompleta.");
            var terms=Tokens(entry.Title+" "+entry.Description);
            var candidates=new List<Candidate>();
            foreach(var (id,description) in canon) {
                var other=Tokens(description);
                int overlap=terms.Intersect(other).Count();
                int denom=Math.Max(1,Math.Min(terms.Count,other.Count));
                decimal score=Math.Round((decimal)overlap/denom,3,MidpointRounding.ToEven);
                if(overlap>=2 && score>=.5m) candidates.Add(new Candidate(id,score,description));
            }
            var top=candidates.OrderByDescending(x=>x.score).ThenBy(x=>x.requisito,StringComparer.Ordinal)
                .Take(5).ToArray();
            var related=entries.Where(e=>e.Id!=entry.Id
                && (string.Equals(e.Title,entry.Title,StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(e.Requirement) && e.Requirement==entry.Requirement)))
                .Select(e=>e.Id).Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            string req=entry.Requirement?.Trim()??"";
            string status=req.Length>0
                ? canon.ContainsKey(req)?"VINCULO_VALIDO":"VINCULO_NAO_ENCONTRADO"
                : top.Length>0 || related.Length>0?"POSSIVEL_DUPLICIDADE":"SEM_CORRESPONDENCIA";
            items.Add(new TriageItem(entry.Id,status,req,top,related,true));
        }
        return new TriageReport(1,"SOMENTE_LEITURA",
            "Resultados heurísticos; sem aprovação, exclusão ou alteração automática.",
            items.Count,items.ToArray());
    }

    public static string Serialize(TriageReport report) =>
        JsonSerializer.Serialize(report,ImprovementRegistry.JsonOptions)+Environment.NewLine;

    public static void Generate(string registry,string inventory,string output,bool check=false)
    {
        var expected=Serialize(Analyze(registry,inventory));
        if(check) {
            if(!File.Exists(output) || Normalize(File.ReadAllText(output))!=Normalize(expected))
                throw new InvalidOperationException("Triagem desatualizada.");
        } else ImprovementRegistry.WriteAtomically(output,expected);
    }
    private static string Normalize(string v) => v.Replace("\r\n","\n").Trim();
    private static HashSet<string> Tokens(string content)
    {
        string decomposed=content.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var normalized=new StringBuilder();
        foreach(char c in decomposed)
            if(CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark)
                normalized.Append(c);
        return Words.Matches(normalized.ToString()).Select(m=>m.Value)
            .Where(t=>!Stop.Contains(t)).ToHashSet(StringComparer.Ordinal);
    }
}
