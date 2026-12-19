using System.Text;
using System.Text.Json;

namespace RAC.MasterCli;

// 32.06.09: rastreabilidade conservadora, sem inferir implementacao por checklist.
public static class MasterRequirementProgress
{
    public sealed record ProgressItem(string id, int etapa, string checklist,
        string classificacaoDocumental, string[] codigoMapeado, string[] testesMapeados,
        string[] evidenciasDocumentais, string[] lacunas,
        string estado, string maturidadeTecnica, string fundamentoMaturidade,
        bool homologado, bool requerRevisaoHumana);

    public sealed record ProgressReport(int schemaVersion, string modo, string fonte,
        string politica, int totalRequisitos, int checklistMarcado,
        int codigoETestesMapeados, int homologados, bool percentualGlobalDisponivel,
        ProgressItem[] requisitos);

    public static ProgressReport Analyze(string root)
    {
        var audit=MasterAudit.Analyze(root);
        var backlog=MasterGapBacklog.Analyze(root);
        if(audit.resumo.total!=backlog.total)
            throw new InvalidDataException("Auditoria e backlog divergentes.");
        var byId=backlog.requisitos.ToDictionary(x=>x.id,StringComparer.Ordinal);
        var items=audit.requisitos.Select(a=>
        {
            if(!byId.TryGetValue(a.id,out var b))
                throw new InvalidDataException("Requisito sem backlog: "+a.id);
            // A maturity hint is never proof that a feature was implemented or tested.
            string maturity=b.codigo.Length>0 && b.testes.Length>0
                ? "CODIGO_E_TESTES_MAPEADOS_NAO_VERIFICADOS"
                : b.codigo.Length>0 ? "SOMENTE_CODIGO_MAPEADO"
                : b.testes.Length>0 ? "SOMENTE_TESTES_MAPEADOS"
                : "SEM_MAPEAMENTO_TECNICO";
            string basis=maturity=="SEM_MAPEAMENTO_TECNICO"
                ? "Nao ha caminhos tecnicos mapeados; verificar historico e codigo antes de concluir ausencia de implementacao."
                : "Caminhos declarados e validados no mapeamento, sem execucao de testes por requisito nem aceite independente.";
            return new ProgressItem(a.id,a.etapa,a.checklist,a.classificacao,
                b.codigo,b.testes,a.evidencias.Select(e=>e.path)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(p=>p,StringComparer.Ordinal).ToArray(),
                b.lacunas,"VERIFICACAO_PENDENTE",maturity,basis,false,true);
        }).ToArray();
        if(items.Length!=byId.Count) throw new InvalidDataException("IDs divergentes.");
        return new ProgressReport(1,"SOMENTE_LEITURA",
            "docs/RAC-MASTER-INVENTARIO.md",
            "Universo exclusivo de requisitos de expansao; mapeamento e checkbox nao comprovam implementacao nem homologacao. Historico fora do denominador. Nenhuma autorizacao operacional.",
            items.Length,items.Count(x=>x.checklist=="MARCADO"),
            items.Count(x=>x.codigoMapeado.Length>0&&x.testesMapeados.Length>0),
            0,false,items);
    }

    public static string Serialize(ProgressReport report) =>
        JsonSerializer.Serialize(report,new JsonSerializerOptions {
            WriteIndented=true,
            Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        })+"\n";

    public static void Generate(string root,string output,bool check=false)
    {
        string expected=Serialize(Analyze(root));
        if(check)
        {
            if(!File.Exists(output) || File.ReadAllText(output,Encoding.UTF8)!=expected)
                throw new InvalidOperationException("Progresso mestre ausente ou desatualizado.");
        }
        else ImprovementRegistry.WriteAtomically(output,expected);
    }
}
