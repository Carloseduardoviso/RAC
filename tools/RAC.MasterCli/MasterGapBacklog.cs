using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

// Preparacao conservadora da etapa 43.06: backlog para revisao; nunca faz aceite nem deploy.
public static class MasterGapBacklog
{
    private static readonly Regex InventoryLine = new(
        @"^- \[([ xX])\] \*\*(\d{2}(?:\.\d{2})+)\*\* (.+)$", RegexOptions.Compiled);
    public sealed record BacklogItem(string id,string descricao,string estadoVerificacao,
        string prioridadeProposta,string responsavel,string[] dependencias,
        string estimativa,string criterioAceite,string[] codigo,string[] testes,
        string[] evidencias,string[] lacunas,string[] possiveisDuplicidades,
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
        var descriptions=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(string line in File.ReadLines(Path.Combine(repoRoot,"docs","RAC-MASTER-INVENTARIO.md")))
        {
            var match=InventoryLine.Match(line);
            if(match.Success) descriptions.Add(match.Groups[2].Value,match.Groups[3].Value);
        }
        var items=new List<BacklogItem>();
        foreach(var req in audit.requisitos)
        {
            mapping.TryGetValue(req.id,out var pair);
            string[] code=pair.code??[];
            string[] tests=pair.tests??[];
            var evidence=req.evidencias.Select(x=>x.path).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            var gaps=new List<string>();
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
                code,tests,evidence,gaps.ToArray(),[],true,false));
        }
        if(items.Count!=audit.resumo.total) throw new InvalidDataException("Inventario e auditoria divergentes.");
        int mapped=items.Count(i=>i.codigo.Length>0 && i.testes.Length>0);
        return new BacklogReport(1,"SOMENTE_LEITURA","docs/RAC-MASTER-INVENTARIO.md",
            "Backlog de verificacao; sem deduplicacao confirmada, estimativas inventadas, aceite, aprovacoes ou operacoes financeiras.",
            items.Count,mapped,items.Count-mapped,items.ToArray());
    }

    public static string Serialize(BacklogReport report) =>
        JsonSerializer.Serialize(report,new JsonSerializerOptions{
            WriteIndented=true,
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
