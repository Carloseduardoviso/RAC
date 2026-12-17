using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

// 44.03: assess documented proposals without approving or executing them.
public static class ImprovementAssessment
{
    private static readonly string[] Criteria =
        ["BENEFICIO", "CUSTO_TOTAL", "RISCO", "VIABILIDADE", "LICENCIAMENTO",
         "SEGURANCA", "CAPACIDADE", "NAO_IMPLEMENTAR"];
    private static readonly HashSet<string> Opinions = new(StringComparer.Ordinal)
        { "FAVORAVEL", "DESFAVORAVEL", "INCONCLUSIVO" };
    public sealed record DeclaredOpinion(string criterio, string parecer,
        string justificativa, string referencia);
    public sealed record ProposalEvidence(string id, DeclaredOpinion[] criterios);
    public sealed record EvidenceFile(int schemaVersion, ProposalEvidence[] avaliacoes);
    public sealed record CriterionAssessment(string criterio, string parecerDeclarado,
        string? justificativa, string? referencia, bool evidenciaVerificada);
    public sealed record AssessmentItem(string id, string titulo, string requisito,
        string statusProposta, string estadoAvaliacao, CriterionAssessment[] criterios,
        string[] pendencias, bool revisaoHumanaObrigatoria, bool aprovado);
    public sealed record AssessmentReport(int schemaVersion, string modo, string politica,
        int total, int comPendencias, int comRestricoes, int paraRevisaoHumana,
        AssessmentItem[] avaliacoes);

    public static AssessmentReport Analyze(string registry, string evidence)
    {
        if (!File.Exists(registry) || !File.Exists(evidence))
            throw new FileNotFoundException("Registro de melhorias ou evidencias ausente.");
        if (string.IsNullOrWhiteSpace(File.ReadAllText(registry)))
            throw new InvalidDataException("Registro vazio ou invalido.");
        var proposals = ImprovementRegistry.Read(registry);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var proposal in proposals)
            if (proposal is null || proposal.Id is null || !Regex.IsMatch(proposal.Id, @"^MEL-\d{6}$")
                || !ids.Add(proposal.Id) || string.IsNullOrWhiteSpace(proposal.Title)
                || string.IsNullOrWhiteSpace(proposal.Description) || string.IsNullOrWhiteSpace(proposal.Status))
                throw new InvalidDataException("Proposta incompleta ou ID repetido.");

        var declared = JsonSerializer.Deserialize<EvidenceFile>(File.ReadAllText(evidence, Encoding.UTF8))
            ?? throw new InvalidDataException("Evidencias invalidas.");
        if (declared.schemaVersion != 1 || declared.avaliacoes is null)
            throw new InvalidDataException("Schema de evidencias invalido.");
        var lookup = new Dictionary<string, Dictionary<string, DeclaredOpinion>>(StringComparer.Ordinal);
        foreach (var entry in declared.avaliacoes)
        {
            if (entry is null || entry.id is null || !ids.Contains(entry.id) || entry.criterios is null
                || !lookup.TryAdd(entry.id, new(StringComparer.Ordinal)))
                throw new InvalidDataException("Avaliacao duplicada, incompleta ou vinculada a proposta inexistente.");
            foreach (var opinion in entry.criterios)
                if (opinion is null || opinion.criterio is null || !Criteria.Contains(opinion.criterio, StringComparer.Ordinal)
                    || !Opinions.Contains(opinion.parecer) || string.IsNullOrWhiteSpace(opinion.justificativa)
                    || string.IsNullOrWhiteSpace(opinion.referencia)
                    || !lookup[entry.id].TryAdd(opinion.criterio, opinion))
                    throw new InvalidDataException("Criterio, parecer ou referencia invalida ou duplicada.");
        }

        var items = proposals.OrderBy(p => p.Id, StringComparer.Ordinal).Select(p =>
        {
            lookup.TryGetValue(p.Id, out var opinions);
            var criteria = Criteria.Select(c => opinions is not null && opinions.TryGetValue(c, out var o)
                ? new CriterionAssessment(c, o.parecer, o.justificativa, o.referencia, false)
                : new CriterionAssessment(c, "NAO_INFORMADO", null, null, false)).ToArray();
            var pending = criteria.Where(c => c.parecerDeclarado is "NAO_INFORMADO" or "INCONCLUSIVO")
                .Select(c => c.criterio).ToArray();
            var restrictions = criteria.Any(c => c.parecerDeclarado == "DESFAVORAVEL");
            var state = pending.Length > 0 ? "INFORMACOES_PENDENTES"
                : restrictions ? "RESTRICOES_DECLARADAS" : "PRONTA_PARA_REVISAO_HUMANA";
            return new AssessmentItem(p.Id, p.Title, p.Requirement ?? "", p.Status, state,
                criteria, pending, true, false);
        }).ToArray();
        return new AssessmentReport(1, "SOMENTE_LEITURA",
            "Pareceres declarados, referencias nao verificadas. NAO_IMPLEMENTAR avalia a justificativa comparativa para implementar em vez de manter o estado atual. Sem notas presumidas, aprovacao, implantacao ou operacao financeira.",
            items.Length, items.Count(i => i.pendencias.Length > 0),
            items.Count(i => i.criterios.Any(c => c.parecerDeclarado == "DESFAVORAVEL")),
            items.Count(i => i.estadoAvaliacao == "PRONTA_PARA_REVISAO_HUMANA"), items);
    }

    public static string Serialize(AssessmentReport report) =>
        JsonSerializer.Serialize(report, ImprovementRegistry.JsonOptions).Replace("\r\n", "\n") + "\n";

    public static void Generate(string registry, string evidence, string output, bool check = false)
    {
        // Reject output paths that refer to either input: the report is derived, never a proposal update.
        var target = Path.GetFullPath(output);
        if (new[] {registry, evidence}.Any(p => string.Equals(Path.GetFullPath(p), target,
                StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Saida nao pode sobrescrever as fontes.");
        var expected = Serialize(Analyze(registry, evidence));
        if (check)
        {
            if (!File.Exists(output) || File.ReadAllText(output).Replace("\r\n", "\n") != expected)
                throw new InvalidOperationException("Avaliacao de melhorias ausente ou desatualizada.");
        }
        else ImprovementRegistry.WriteAtomically(output, expected);
    }
}
