using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

// 44.04: a consultative backlog, never an approval or execution queue.
public static class ImprovementPrioritization
{
    public sealed record DeclaredPlan(string id, string? prioridade, string? justificativaPrioridade,
        string? responsavel, decimal? estimativaHoras, string? referenciaEstimativa,
        string[]? dependencias, string? criterioAceite, string? referenciaAceite);
    public sealed record PlanFile(int schemaVersion, DeclaredPlan[] planos);
    public sealed record Dependency(string id, string tipo, string estado);
    public sealed record PriorityItem(string id, string titulo, string requisito, string statusProposta, string prioridadeProposta,
        string? justificativaPrioridade, string? responsavel, decimal? estimativaHoras,
        string? referenciaEstimativa, Dependency[] dependencias, string? criterioAceite,
        string? referenciaAceite, string estadoAvaliacao, string estadoPlanejamento,
        string[] pendencias, bool revisaoHumanaObrigatoria, bool aprovado);
    public sealed record PriorityReport(int schemaVersion, string modo, string politica, int total,
        int semPrioridade, int comPendencias, int paraRevisaoHumana, PriorityItem[] propostas);

    private static readonly Regex InventoryId = new(
        @"^- \[[ xX]\] \*\*(\d{2}(?:\.\d{2})+)\*\*", RegexOptions.Compiled);
    private static bool Missing(string? value) => string.IsNullOrWhiteSpace(value);

    public static PriorityReport Analyze(string registry, string evidence, string plan, string inventory)
    {
        if (!File.Exists(plan) || !File.Exists(inventory))
            throw new FileNotFoundException("Plano de prioridades ou inventario ausente.");
        // Recalculate rather than trusting a saved assessment that could be obsolete.
        var assessments = ImprovementAssessment.Analyze(registry,evidence);
        var proposals = assessments.avaliacoes.ToDictionary(x=>x.id,StringComparer.Ordinal);
        var requirementIds = new HashSet<string>(StringComparer.Ordinal);
        foreach(var line in File.ReadLines(inventory))
        {
            var match=InventoryId.Match(line);
            if(match.Success && !requirementIds.Add(match.Groups[1].Value))
                throw new InvalidDataException("ID de requisito duplicado no inventario.");
        }
        if(requirementIds.Count==0) throw new InvalidDataException("Inventario sem requisitos.");

        var source=JsonSerializer.Deserialize<PlanFile>(File.ReadAllText(plan))
            ?? throw new InvalidDataException("Plano invalido.");
        if(source.schemaVersion!=1 || source.planos is null)
            throw new InvalidDataException("Schema de planejamento invalido.");
        var declared=new Dictionary<string,DeclaredPlan>(StringComparer.Ordinal);
        foreach(var entry in source.planos)
        {
            if(entry is null || entry.id is null || !proposals.ContainsKey(entry.id)
                || !declared.TryAdd(entry.id,entry))
                throw new InvalidDataException("Plano duplicado ou proposta inexistente.");
            if(entry.prioridade is not null && !Regex.IsMatch(entry.prioridade,@"\AP[0-6]\z"))
                throw new InvalidDataException("Prioridade fora de P0-P6.");
            if(entry.estimativaHoras is <=0)
                throw new InvalidDataException("Estimativa deve ser positiva.");
            if(entry.dependencias is not null)
            {
                var seen=new HashSet<string>(StringComparer.Ordinal);
                foreach(var dependency in entry.dependencias)
                    if(dependency is null || dependency==entry.id || !seen.Add(dependency)
                        || (!proposals.ContainsKey(dependency) && !requirementIds.Contains(dependency)))
                        throw new InvalidDataException("Dependencia inexistente, propria ou duplicada.");
            }
        }

        var items=new Dictionary<string,PriorityItem>(StringComparer.Ordinal);
        foreach(var assessment in assessments.avaliacoes)
        {
            declared.TryGetValue(assessment.id,out var d);
            var dependencies=(d?.dependencias??[]).OrderBy(x=>x,StringComparer.Ordinal).Select(id=>
                new Dependency(id,proposals.ContainsKey(id)?"PROPOSTA":"REQUISITO",
                    "VALIDACAO_HUMANA_PENDENTE")).ToArray();
            var missing=new List<string>();
            if(!requirementIds.Contains(assessment.requisito)) missing.Add("VINCULAR_REQUISITO_CANONICO");
            if(assessment.statusProposta!="PROPOSTA") missing.Add("REVISAR_STATUS_PROPOSTA");
            if(d?.prioridade is null || Missing(d.justificativaPrioridade)) missing.Add("JUSTIFICAR_PRIORIDADE");
            if(Missing(d?.responsavel)) missing.Add("DEFINIR_RESPONSAVEL");
            if(d?.estimativaHoras is null || Missing(d.referenciaEstimativa)) missing.Add("FUNDAMENTAR_ESTIMATIVA");
            if(d?.dependencias is null) missing.Add("DECLARAR_DEPENDENCIAS");
            if(Missing(d?.criterioAceite) || Missing(d?.referenciaAceite)) missing.Add("DEFINIR_ACEITE_E_EVIDENCIA");
            bool assessmentBlocked=assessment.estadoAvaliacao!="PRONTA_PARA_REVISAO_HUMANA";
            if(assessmentBlocked) missing.Add("REVISAR_AVALIACAO");
            if(dependencies.Length>0) missing.Add("VALIDAR_DEPENDENCIAS");
            string state=assessmentBlocked?"AVALIACAO_PENDENTE_OU_RESTRITA":
                missing.Count>0?"PLANEJAMENTO_PENDENTE":"PRONTA_PARA_REVISAO_HUMANA";
            items.Add(assessment.id,new PriorityItem(assessment.id,assessment.titulo,assessment.requisito,assessment.statusProposta,
                d?.prioridade??"NAO_DEFINIDA",d?.justificativaPrioridade,d?.responsavel,d?.estimativaHoras,
                d?.referenciaEstimativa,dependencies,d?.criterioAceite,d?.referenciaAceite,
                assessment.estadoAvaliacao,state,missing.ToArray(),true,false));
        }
        // Kahn-style ordering: prerequisites precede dependents; P0-P6 and ID break ties.
        // Canonical requirement dependencies are visible but not assumed satisfied by a checkbox.
        var ordered=new List<PriorityItem>();
        var remaining=new HashSet<string>(items.Keys,StringComparer.Ordinal);
        while(remaining.Count>0)
        {
            var next=remaining.Select(i=>items[i])
                .Where(i=>i.dependencias.All(dep=>dep.tipo!="PROPOSTA" || !remaining.Contains(dep.id)))
                .OrderBy(i=>i.prioridadeProposta=="NAO_DEFINIDA"?7:i.prioridadeProposta[1]-'0')
                .ThenBy(i=>i.id,StringComparer.Ordinal).FirstOrDefault();
            if(next is null) throw new InvalidDataException("Ciclo nas dependencias de propostas.");
            ordered.Add(next);
            remaining.Remove(next.id);
        }
        return new PriorityReport(1,"SOMENTE_LEITURA",
            "Ordem de consulta por dependencias e prioridade declarada P0-P6. Nao e fila de execucao; requisitos e dependencias exigem validacao independente. Sem prioridade ou estimativa inventada, aprovacao ou operacao financeira.",
            ordered.Count,ordered.Count(i=>i.prioridadeProposta=="NAO_DEFINIDA"),
            ordered.Count(i=>i.pendencias.Length>0),
            ordered.Count(i=>i.estadoPlanejamento=="PRONTA_PARA_REVISAO_HUMANA"),ordered.ToArray());
    }

    public static string Serialize(PriorityReport report)=>
        JsonSerializer.Serialize(report,ImprovementRegistry.JsonOptions).Replace("\r\n","\n")+"\n";

    public static void Generate(string registry,string evidence,string plan,string inventory,string output,bool check=false)
    {
        string target=Path.GetFullPath(output);
        if(new[]{registry,evidence,plan,inventory}.Any(p=>string.Equals(Path.GetFullPath(p),target,StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Saida nao pode sobrescrever as fontes.");
        string expected=Serialize(Analyze(registry,evidence,plan,inventory));
        if(check)
        {
            if(!File.Exists(output)||File.ReadAllText(output).Replace("\r\n","\n")!=expected)
                throw new InvalidOperationException("Priorizacao ausente ou desatualizada.");
        }
        else ImprovementRegistry.WriteAtomically(output,expected);
    }
}
