using System.Text;
using System.Text.Json;

namespace RAC.MasterCli;

// Etapa 43.03: scorecard conservador, fundamentado apenas em estados rastreaveis.
public static class MasterValueScorecard
{
    public sealed record ScoreMetric(string dominio,string indicador,string estado,
        int? numerador,int? denominador,string unidade,string fonte,string interpretacao);
    public sealed record ScoreReport(int schemaVersion,string modo,string politica,
        string avaliacaoGeral,int requisitos,int requisitosHomologados,
        ScoreMetric[] indicadores,bool autorizaOperacoesFinanceiras);

    public static ScoreReport Analyze(string root)
    {
        var audit=MasterAudit.Analyze(root);
        var backlog=MasterGapBacklog.Analyze(root);
        var review=MasterPriorityReview.Analyze(root);
        var catalog=MasterCapabilityCatalog.Analyze(root);
        var maturity=MasterMaturityAssessment.Analyze(root);
        if(audit.resumo.total!=backlog.total || review.total!=backlog.total ||
            maturity.totalRequisitos!=backlog.total)
            throw new InvalidDataException("Fontes do scorecard com totais divergentes.");
        int mapped=backlog.comMapeamentoTecnico;
        int marked=audit.resumo.checklistMarcado;
        int unverified=audit.resumo.revisaoPendente;
        int benefitMissing=review.semBeneficioComprovado;
        var metrics=new ScoreMetric[]
        {
            new("QUALIDADE","Requisitos com vinculo tecnico de codigo e testes","CONTAGEM_DOCUMENTAL",
                mapped,backlog.total,"requisitos","RAC-MASTER-LACUNAS.json",
                "Mapeamento de caminho de arquivos nao prova qualidade funcional ou testes homologados."),
            new("QUALIDADE","Requisitos sem codigo mapeado","CONTAGEM_DOCUMENTAL",
                backlog.requisitos.Count(item=>item.codigo.Length==0),backlog.total,"requisitos","RAC-MASTER-LACUNAS.json",
                "Ausencia de mapeamento de caminho nao comprova ausencia de implementacao."),
            new("QUALIDADE","Requisitos sem testes mapeados","CONTAGEM_DOCUMENTAL",
                backlog.requisitos.Count(item=>item.testes.Length==0),backlog.total,"requisitos","RAC-MASTER-LACUNAS.json",
                "Ausencia de mapeamento nao significa teste inexistente ou reprovado."),
            new("GOVERNANCA","Requisitos com sugestoes de duplicidade","CONTAGEM_DOCUMENTAL",
                backlog.requisitos.Count(item=>item.possiveisDuplicidades.Length>0),backlog.total,"requisitos","RAC-MASTER-LACUNAS.json",
                "Contagem de IDs com candidatos, nao de duplicidades confirmadas nem de grupos; nenhum ID removido."),
            new("GOVERNANCA","Requisitos sem responsavel atribuido","CONTAGEM_DOCUMENTAL",
                backlog.requisitos.Count(item=>item.responsavel=="NAO_ATRIBUIDO"),backlog.total,"requisitos","RAC-MASTER-LACUNAS.json",
                "Lacuna de planejamento; nao atribui pessoas ou responsabilidades."),
            new("GOVERNANCA","Requisitos sem estimativa","CONTAGEM_DOCUMENTAL",
                backlog.requisitos.Count(item=>item.estimativa=="NAO_ESTIMADA"),backlog.total,"requisitos","RAC-MASTER-LACUNAS.json",
                "Lacuna de planejamento; nao presume prazo, custo ou capacidade."),
            new("GOVERNANCA","Requisitos com dependencias sugeridas nao confirmadas","CONTAGEM_DOCUMENTAL",
                backlog.requisitos.Count(item=>item.dependenciasSugeridas.Any(hint=>!hint.confirmada)),backlog.total,"requisitos","RAC-MASTER-LACUNAS.json",
                "Sugestoes de relacionamento entre etapas nao constituem dependencias aprovadas, prontidao ou autorizacao."),
            new("QUALIDADE","Requisitos com revisao humana pendente","CONTAGEM_DOCUMENTAL",
                unverified,audit.resumo.total,"requisitos","RAC-MASTER-AUDITORIA.json",
                "Contagem de itens sem verificacao independente; nao significa que estejam sem codigo."),
            new("GOVERNANCA","Itens marcados no checklist","CONTAGEM_DOCUMENTAL",
                marked,audit.resumo.total,"requisitos","RAC-MASTER-INVENTARIO.md",
                "Marcacao nao equivale a aceite homologado."),
            new("GOVERNANCA","Requisitos nao marcados no inventario","CONTAGEM_DOCUMENTAL",
                audit.resumo.checklistNaoMarcado,audit.resumo.total,"requisitos","RAC-MASTER-INVENTARIO.md",
                "Pendencia de checklist no universo das expansoes; nao mede percentual de implementacao do RAC completo."),
            new("GOVERNANCA","Requisitos homologados com evidencia independente","CONTAGEM_DOCUMENTAL",
                audit.resumo.comprovadosHomologados,audit.resumo.total,"requisitos","RAC-MASTER-AUDITORIA.json",
                "Homologacao comprovada somente pelo criterio estrito do auditor; nao equivale a sistemas existentes em producao."),
            new("VALOR","Beneficios realizados comprovados","SEM_EVIDENCIA_INDEPENDENTE",
                null,null,"nao apurado","RAC-MASTER-REVISAO-PRIORIDADES.json",
                "Nenhum resultado financeiro ou beneficio e inferido sem evidencias reais."),
            new("VALOR","Requisitos sem beneficio comprovado nesta revisao","CONTAGEM_DOCUMENTAL",
                benefitMissing,review.total,"requisitos","RAC-MASTER-REVISAO-PRIORIDADES.json",
                "Pendencia documental, nao conclusao de ausencia de beneficios."),
            new("SUSTENTABILIDADE","Consumo operacional e custo de infraestrutura","SEM_MEDICAO_HOMOLOGADA",
                null,null,"nao apurado","SEM_FONTE_MEDIDA",
                "Nao presume uso energetico, custo, impacto ou ganho."),
            new("SUSTENTABILIDADE","Continuidade e recuperacao homologadas","SEM_EVIDENCIA_INDEPENDENTE",
                null,null,"nao apurado","RAC-MASTER-MATURIDADE.json",
                "Niveis de maturidade ainda dependem de aceite e testes independentes."),
            new("GOVERNANCA","Referencias de catalogo nao homologadas","CONTAGEM_DOCUMENTAL",
                catalog.total-catalog.homologados,catalog.total,"referencias","RAC-MASTER-CATALOGO.json",
                "Componentes catalogados nao sao estrategias autorizadas.")
        };
        return new ScoreReport(1,"SOMENTE_LEITURA",
            "Scorecard tecnico preliminar; metricas documentais nao sao resultados de negocio nem comprovacao de desempenho ou sustentabilidade.",
            "EVIDENCIAS_PENDENTES",backlog.total,audit.resumo.comprovadosHomologados,
            metrics,false);
    }

    public static string Serialize(ScoreReport report) =>
        JsonSerializer.Serialize(report,new JsonSerializerOptions {
            WriteIndented=true,NewLine="\n",
            Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        })+"\n";

    public static void Generate(string root,string output,bool check=false)
    {
        string expected=Serialize(Analyze(root));
        if(check)
        {
            if(!File.Exists(output)||File.ReadAllText(output,Encoding.UTF8)!=expected)
                throw new InvalidOperationException("Scorecard 43.03 ausente ou desatualizado.");
        }
        else ImprovementRegistry.WriteAtomically(output,expected);
    }
}
