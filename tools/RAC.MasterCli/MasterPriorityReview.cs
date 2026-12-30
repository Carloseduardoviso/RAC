using System.Text;
using System.Text.Json;

namespace RAC.MasterCli;

// 43.05: revisao de prioridades e beneficios, somente leitura e sem aceite automatico.
public static class MasterPriorityReview
{
    public sealed record ReviewItem(string id,string prioridadeAtual,string beneficioRealizado,
        string evidenciaBeneficio,string recomendacao,string[] pendencias,
        bool decisaoHumanaObrigatoria,bool aprovado);
    public sealed record ReviewReport(int schemaVersion,string modo,string politica,
        string fonte,int total,int semBeneficioComprovado,int semPrioridadeValidada,
        ReviewItem[] revisoes);

    public static ReviewReport Analyze(string repoRoot)
    {
        var backlog=MasterGapBacklog.Analyze(repoRoot);
        var items=backlog.requisitos.Select(req=>
        {
            var issues=new List<string>();
            if(req.prioridadeProposta=="NAO_DEFINIDA")
                issues.Add("VALIDAR_PRIORIDADE");
            if(req.responsavel=="NAO_ATRIBUIDO")
                issues.Add("ATRIBUIR_RESPONSAVEL");
            issues.Add("COMPROVAR_BENEFICIO_REALIZADO");
            issues.Add("VALIDAR_CUSTO_RISCO_CAPACIDADE");
            issues.Add("OBTER_DECISAO_HUMANA");
            return new ReviewItem(req.id,req.prioridadeProposta,
                "NAO_COMPROVADO","NAO_APRESENTADA","REVISAR",
                issues.ToArray(),true,false);
        }).ToArray();
        return new ReviewReport(1,"SOMENTE_LEITURA",
            "Revisao tecnica preliminar; sem percentuais inventados, ganho presumido, aceite automatico ou ordem financeira.",
            "docs/RAC-MASTER-LACUNAS.json",items.Length,items.Length,
            items.Count(x=>x.prioridadeAtual=="NAO_DEFINIDA"),items);
    }

    public static string Serialize(ReviewReport report)=>
        JsonSerializer.Serialize(report,new JsonSerializerOptions {
            WriteIndented=true,NewLine="\n",Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        })+"\n";

    public static void Generate(string root,string output,bool check=false)
    {
        string expected=Serialize(Analyze(root));
        if(check)
        {
            if(!File.Exists(output) || File.ReadAllText(output,Encoding.UTF8)!=expected)
                throw new InvalidOperationException("Revisao 43.05 ausente ou desatualizada.");
        }
        else ImprovementRegistry.WriteAtomically(output,expected);
    }
}
