using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

// Preparacao conservadora da etapa 43.06: backlog para revisao; nunca faz aceite nem deploy.
public static class MasterGapBacklog
{
    private static readonly Regex InventoryLine = new(
        @"^- \[([ xX])\] \*\*(\d{2}(?:\.\d{2})+)\*\* (.+)$", RegexOptions.Compiled);
    public sealed record DependencyHint(string etapaOrigem,string[] etapasRelacionadas,string fundamento,
        bool confirmada);
    public sealed record BacklogItem(string id,string descricao,string estadoVerificacao,
        string prioridadeProposta,string responsavel,string[] dependencias,
        string estimativa,string criterioAceite,string[] codigo,string[] testes,
        string[] evidencias,string[] lacunas,string[] possiveisDuplicidades,
        string[] requisitosComMesmoMapeamento,
        DependencyHint[] dependenciasSugeridas,string[] referenciasDeEtapasInexistentes,
        string criterioAceiteVerificavel,
        bool revisaoHumanaObrigatoria,bool aprovado);
    public sealed record BacklogReport(int schemaVersion,string modo,string fonte,
        string politica,int total,int comMapeamentoTecnico,int semMapeamentoTecnico,
        BacklogItem[] requisitos);

    public static BacklogReport Analyze(string repoRoot)
    {
        var audit=MasterAudit.Analyze(repoRoot);
        string doc=Path.Combine(repoRoot,"docs","RAC-MASTER-MAPEAMENTO-TECNICO.json");
        var mapping=new Dictionary<string,(string[] code,string[] tests)>(StringComparer.Ordinal);
        if(File.Exists(doc))
        {
            using var json=JsonDocument.Parse(File.ReadAllText(doc,Encoding.UTF8));
            foreach(var map in json.RootElement.GetProperty("mapeamentos").EnumerateArray())
            {
                string id=map.GetProperty("id").GetString() ?? "";
                mapping.Add(id,(
                    map.GetProperty("codigo").EnumerateArray().Select(x=>x.GetString()??"").ToArray(),
                    map.GetProperty("testes").EnumerateArray().Select(x=>x.GetString()??"").ToArray()));
            }
        }
        // Same source/test paths are review hints, not evidence of functional duplication.
        static string MappingKey(string[] code,string[] tests) =>
            string.Join("\u001f",code.OrderBy(x=>x,StringComparer.Ordinal)) + "\u001e" +
            string.Join("\u001f",tests.OrderBy(x=>x,StringComparer.Ordinal));
        var sharedMappings=mapping.Where(x=>x.Value.code.Length>0 && x.Value.tests.Length>0)
            .GroupBy(x=>MappingKey(x.Value.code,x.Value.tests),StringComparer.Ordinal)
            .Where(group=>group.Count()>1)
            .SelectMany(group=>{
                var ids=group.Select(x=>x.Key).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
                return ids.Select(id=>(id,others:ids.Where(other=>other!=id).ToArray()));
            }).ToDictionary(x=>x.id,x=>x.others,StringComparer.Ordinal);
        var descriptions=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(string line in File.ReadLines(Path.Combine(repoRoot,"docs","RAC-MASTER-INVENTARIO.md")))
        {
            var match=InventoryLine.Match(line);
            if(match.Success) descriptions.Add(match.Groups[2].Value,match.Groups[3].Value);
        }
        var etapaHints=ExtractStageHints(repoRoot);
        // 32.06.06: document invalid stage references without promoting hints to dependencies.
        var declaredStages=audit.requisitos.Select(x=>x.etapa.ToString("D2"))
            .ToHashSet(StringComparer.Ordinal);
        // 32.06: only exact normalized descriptions; candidates are never merged or approved.
        var duplicateCandidates=audit.requisitos
            .GroupBy(req=>Regex.Replace(req.descricao.Normalize(NormalizationForm.FormC).Trim(),@"\s+"," "),
                StringComparer.OrdinalIgnoreCase)
            .Where(group=>group.Key.Length>0 && group.Count()>1)
            .SelectMany(group=>{
                var ids=group.Select(req=>req.id).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
                return ids.Select(id=>(id,others:ids.Where(other=>other!=id).ToArray()));
            })
            .ToDictionary(x=>x.id,x=>x.others,StringComparer.Ordinal);
        var items=new List<BacklogItem>();
        foreach(var req in audit.requisitos)
        {
            mapping.TryGetValue(req.id,out var pair);
            string[] code=pair.code??[];
            string[] tests=pair.tests??[];
            var evidence=req.evidencias.Select(x=>x.path).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            var hints=etapaHints.TryGetValue(req.etapa,out var proposedStages)
                ? new[]{new DependencyHint(req.etapa.ToString("D2"),proposedStages,
                    "Convergencia/dependencias citadas no plano diretor; sugestao nao homologada.",false)}
                : Array.Empty<DependencyHint>();
            var invalidStages=hints.SelectMany(hint=>hint.etapasRelacionadas)
                .Where(stage=>!declaredStages.Contains(stage))
                .Distinct(StringComparer.Ordinal).OrderBy(stage=>stage,StringComparer.Ordinal).ToArray();
            var gaps=new List<string>();
            if(invalidStages.Length>0)
                gaps.Add("REVISAR_REFERENCIA_DE_ETAPA_INEXISTENTE");
            if(code.Length==0) gaps.Add("MAPEAR_CODIGO");
            if(tests.Length==0) gaps.Add("MAPEAR_TESTES");
            gaps.Add("VALIDAR_COMPORTAMENTO_E_ACEITE");
            gaps.Add("REVISAR_DEPENDENCIAS_E_ESTIMATIVA");
            gaps.Add("HOMOLOGAR_EM_AMBIENTE_ISOLADO");
            string priority=req.etapa is >=8 and <=9 ? "P0_AVALIAR" :
                req.etapa is >=10 and <=12 ? "P1_AVALIAR" : "NAO_DEFINIDA";
            items.Add(new BacklogItem(
                req.id,req.descricao,"REVISAO_PENDENTE",priority,
                "NAO_ATRIBUIDO",[],"NAO_ESTIMADA",
                "Verificar criterios do requisito, execucao de testes e aceite humano.",
                code,tests,evidence,gaps.ToArray(),duplicateCandidates.GetValueOrDefault(req.id)??[],
                sharedMappings.GetValueOrDefault(req.id)??[],hints,
                invalidStages,"Verificar em ambiente isolado: codigo e testes ligados ao ID, logs e aceite independente.",
                true,false));
        }
        if(items.Count!=audit.resumo.total) throw new InvalidDataException("Inventario e auditoria divergentes.");
        int mapped=items.Count(i=>i.codigo.Length>0 && i.testes.Length>0);
        return new BacklogReport(1,"SOMENTE_LEITURA","docs/RAC-MASTER-INVENTARIO.md",
            "Backlog de verificacao; sem deduplicacao confirmada, estimativas inventadas, aceite, aprovacoes ou operacoes financeiras.",
            items.Count,mapped,items.Count-mapped,items.ToArray());
    }

    private static Dictionary<int,string[]> ExtractStageHints(string root)
    {
        var results=new Dictionary<int,string[]>();
        string file=Path.Combine(root,"docs","ETAPA-24-43-PLANO-DIRETOR.md");
        if(!File.Exists(file)) return results;
        int stage=-1;
        var stageHeader=new Regex(@"^## Etapa (\d{2})\b",RegexOptions.Compiled);
        var hintLine=new Regex(@"^Prioridade proposta:.*Convergência/dependências de referência:\s*(.*)$",RegexOptions.Compiled|RegexOptions.IgnoreCase);
        foreach(string line in File.ReadLines(file,Encoding.UTF8))
        {
            var header=stageHeader.Match(line);
            if(header.Success){stage=int.Parse(header.Groups[1].Value);continue;}
            var hint=hintLine.Match(line);
            if(stage>=0 && hint.Success)
            {
                // Only the leading declared references are dependency hints.
                // A substage reference contributes its parent stage, not each numeric segment.
                var declared=Regex.Match(hint.Groups[1].Value,
                    @"^\s*(\d{2}(?:\.\d{2})*(?:\s*,\s*\d{2}(?:\.\d{2})*)*)(?=\s*(?:\.(?!\d)|$))");
                if(!declared.Success) continue;
                var values=declared.Groups[1].Value.Split(',')
                    .Select(value=>value.Trim().Split('.')[0]).Where(v=>v!=stage.ToString("D2"))
                    .Distinct(StringComparer.Ordinal).OrderBy(v=>v,StringComparer.Ordinal).ToArray();
                if(values.Length>0)results[stage]=values;
            }
        }
        return results;
    }

    public static string Serialize(BacklogReport report) =>
        JsonSerializer.Serialize(report,new JsonSerializerOptions{
            WriteIndented=true,NewLine="\n",
            Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})+"\n";

    public static void Generate(string repoRoot,string path,bool check=false)
    {
        string text=Serialize(Analyze(repoRoot));
        if(check)
        {
            if(!File.Exists(path) || File.ReadAllText(path,Encoding.UTF8)!=text)
                throw new InvalidOperationException("Backlog 43.06 ausente ou desatualizado.");
        }
        else ImprovementRegistry.WriteAtomically(path,text);
    }
}
