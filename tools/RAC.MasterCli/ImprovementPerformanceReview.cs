using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

// 44.06: documentary review of declared operational evidence, never an actuator.
public static class ImprovementPerformanceReview
{
    public sealed record Measurement(string indicador,string unidade,string direcao,
        decimal? baseline,decimal? resultado,DateOnly? inicioBaseline,DateOnly? fimBaseline,
        string? referenciaBaseline,string? referenciaResultado,bool metodoComparavel);
    public sealed record Observation(string id,string categoria,string requisito,string? proposta,
        string componente,string ambiente,DateOnly inicio,DateOnly fim,string descricao,string referencia,
        string? severidade,string? estadoIncidente,Measurement? medicao,string? acaoProposta,string? justificativaAcao);
    public sealed record ReviewInput(int schemaVersion,DateOnly dataReferencia,Observation[] observacoes);
    public sealed record ReviewItem(Observation observacao,string estadoMedicao,decimal? variacaoAbsoluta,
        string recomendacao,string[] pendencias,bool evidenciaVerificada,bool revisaoHumanaObrigatoria,
        bool aprovado,bool alteracaoAutorizada);
    public sealed record RegistryGap(string id,string tipo,string titulo);
    public sealed record DocumentaryContext(int requisitos,int requisitosHomologados,string estadoScorecard);
    public sealed record ReviewReport(int schemaVersion,string modo,string politica,DateOnly dataReferencia,
        DocumentaryContext contextoDocumental,int total,int comPendencias,int regressoesDeclaradas,
        int incidentesAbertosDeclarados,RegistryGap[] registrosSemRevisao,ReviewItem[] itens);

    private static readonly HashSet<string> Categories=new(StringComparer.Ordinal)
        {"DESEMPENHO","INCIDENTE","DIVIDA_TECNICA","FEEDBACK","VALOR_REALIZADO"};
    private static readonly HashSet<string> Environments=new(StringComparer.Ordinal)
        {"DESENVOLVIMENTO","LABORATORIO","PAPER","TESTNET","PRODUCAO"};
    private static readonly HashSet<string> Actions=new(StringComparer.Ordinal)
        {"CORRIGIR","SIMPLIFICAR","AVALIAR_APOSENTADORIA","MANTER","INVESTIGAR"};
    private static readonly Regex InventoryId=new(@"^- \[[ xX]\] \*\*(\d{2}(?:\.\d{2})+)\*\*",RegexOptions.Compiled);
    private static bool Missing(string? s)=>string.IsNullOrWhiteSpace(s);

    public static ReviewReport Analyze(string root,string registry,string input)
    {
        string inventory=Path.Combine(root,"docs","RAC-MASTER-INVENTARIO.md");
        if(!File.Exists(registry)||!File.Exists(input)||!File.Exists(inventory))
            throw new FileNotFoundException("Registro, observacoes ou inventario ausente.");
        if(string.IsNullOrWhiteSpace(File.ReadAllText(registry)))
            throw new InvalidDataException("Registro vazio.");
        var proposals=new Dictionary<string,Improvement>(StringComparer.Ordinal);
        foreach(var p in ImprovementRegistry.Read(registry))
            if(p is null||p.Id is null||!Regex.IsMatch(p.Id,@"\AMEL-\d{6}\z")||Missing(p.Title)||!proposals.TryAdd(p.Id,p))
                throw new InvalidDataException("Proposta invalida ou repetida.");
        var requirements=new HashSet<string>(StringComparer.Ordinal);
        foreach(var line in File.ReadLines(inventory))
        {
            var m=InventoryId.Match(line);
            if(m.Success&&!requirements.Add(m.Groups[1].Value)) throw new InvalidDataException("Requisito duplicado.");
        }
        if(requirements.Count==0) throw new InvalidDataException("Inventario sem requisitos.");
        var source=JsonSerializer.Deserialize<ReviewInput>(File.ReadAllText(input))
            ??throw new InvalidDataException("Revisao invalida.");
        if(source.schemaVersion!=1||source.dataReferencia==default||source.observacoes is null)
            throw new InvalidDataException("Schema ou data invalida.");
        var ids=new HashSet<string>(StringComparer.Ordinal);
        var reviewed=new HashSet<string>(StringComparer.Ordinal);
        var items=new List<ReviewItem>();
        foreach(var o in source.observacoes)
        {
            if(o is null||o.id is null||!Regex.IsMatch(o.id,@"\AREV-\d{6}\z")||!ids.Add(o.id)
                ||!Categories.Contains(o.categoria)||!Environments.Contains(o.ambiente)
                ||!requirements.Contains(o.requisito)||Missing(o.componente)||Missing(o.descricao)||Missing(o.referencia)
                ||o.inicio==default||o.fim<o.inicio||o.fim>source.dataReferencia)
                throw new InvalidDataException("Observacao de desempenho invalida ou duplicada.");
            if(o.proposta is not null)
            {
                if(!proposals.TryGetValue(o.proposta,out var p)
                    ||(!Missing(p.Requirement)&&p.Requirement!=o.requisito))
                    throw new InvalidDataException("Vinculo de proposta incorreto.");
                if((p.Type=="INCIDENTE"&&o.categoria=="INCIDENTE")||(p.Type=="FEEDBACK"&&o.categoria=="FEEDBACK"))
                    reviewed.Add(p.Id);
            }
            var gaps=new List<string>();
            if(o.acaoProposta is not null&&(!Actions.Contains(o.acaoProposta)||Missing(o.justificativaAcao)))
                throw new InvalidDataException("Acao proposta invalida ou sem justificativa.");
            if(o.categoria=="INCIDENTE")
            {
                if(o.severidade is null) gaps.Add("CLASSIFICAR_SEVERIDADE");
                else if(o.severidade is not ("CRITICA" or "ALTA" or "MEDIA" or "BAIXA"))
                    throw new InvalidDataException("Severidade invalida.");
                if(o.estadoIncidente is null) gaps.Add("INFORMAR_ESTADO_INCIDENTE");
                else if(o.estadoIncidente is not ("ABERTO" or "EM_ANALISE" or "ENCERRADO_DECLARADO"))
                    throw new InvalidDataException("Estado de incidente invalido.");
            }
            else if(o.severidade is not null||o.estadoIncidente is not null)
                throw new InvalidDataException("Atributos de incidente em outra categoria.");
            decimal? delta=null;
            string metricState="NAO_APLICAVEL";
            if(o.medicao is { } m)
            {
                if(Missing(m.indicador)||Missing(m.unidade)||m.direcao is not ("MAIOR_MELHOR" or "MENOR_MELHOR"))
                    throw new InvalidDataException("Definicao de medicao invalida.");
                if(m.inicioBaseline is { } start && (start==default||start>=o.inicio)
                    ||m.fimBaseline is { } end && (end==default||end>=o.inicio)
                    ||m.inicioBaseline>m.fimBaseline)
                    throw new InvalidDataException("Periodo baseline invalido ou sobreposto.");
                if(m.baseline is null||m.resultado is null||m.inicioBaseline is null||m.fimBaseline is null
                    ||Missing(m.referenciaBaseline)||Missing(m.referenciaResultado)||!m.metodoComparavel)
                {
                    metricState="SEM_COMPARACAO_VALIDADA";
                    gaps.Add("COMPLETAR_MEDICAO_COMPARAVEL");
                }
                else
                {
                    delta=m.resultado.Value-m.baseline.Value;
                    metricState=delta==0?"SEM_VARIACAO_DECLARADA":
                        (m.direcao=="MAIOR_MELHOR"?delta>0:delta<0)?"MELHORA_DECLARADA":"REGRESSAO_DECLARADA";
                }
            }
            else if(o.categoria is "DESEMPENHO" or "VALOR_REALIZADO")
            {
                metricState="NAO_MEDIDO";
                gaps.Add("COLETAR_MEDICAO_REAL");
            }
            if(o.acaoProposta is null) gaps.Add("FUNDAMENTAR_ACAO_PROPOSTA");
            string recommendation=metricState=="REGRESSAO_DECLARADA"||o.categoria=="INCIDENTE"||o.categoria=="DIVIDA_TECNICA"
                ?"INVESTIGAR_CORRECAO":metricState=="MELHORA_DECLARADA"?"VALIDAR_MELHORA":
                o.acaoProposta is not null?"REVISAR_ACAO_PROPOSTA":"COLETAR_EVIDENCIA_E_TRIAR";
            items.Add(new ReviewItem(o,metricState,delta,recommendation,gaps.ToArray(),false,true,false,false));
        }
        var score=MasterValueScorecard.Analyze(root);
        var gapsRegistry=proposals.Values.Where(p=>p.Type=="INCIDENTE"||p.Type=="FEEDBACK")
            .Where(p=>!reviewed.Contains(p.Id)).OrderBy(p=>p.Id,StringComparer.Ordinal)
            .Select(p=>new RegistryGap(p.Id,p.Type,p.Title)).ToArray();
        var ordered=items.OrderBy(i=>i.observacao.id,StringComparer.Ordinal).ToArray();
        return new ReviewReport(1,"SOMENTE_LEITURA",
            "Revisao documental de observacoes declaradas; variacao absoluta somente com baseline e resultado comparaveis declarados. Contagens documentais nao medem desempenho ou retorno. Sem aprovacao, aposentadoria, alteracao de servicos ou operacao financeira.",
            source.dataReferencia,new DocumentaryContext(score.requisitos,score.requisitosHomologados,score.avaliacaoGeral),
            ordered.Length,ordered.Count(i=>i.pendencias.Length>0),
            ordered.Count(i=>i.estadoMedicao=="REGRESSAO_DECLARADA"),
            ordered.Count(i=>i.observacao.categoria=="INCIDENTE"&&i.observacao.estadoIncidente is "ABERTO" or "EM_ANALISE"),
            gapsRegistry,ordered);
    }

    public static string Serialize(ReviewReport report)=>
        JsonSerializer.Serialize(report,ImprovementRegistry.JsonOptions).Replace("\r\n","\n")+"\n";

    public static void Generate(string root,string registry,string input,string output,bool check=false)
    {
        string target=Path.GetFullPath(output);
        if(new[]{registry,input,Path.Combine(root,"docs","RAC-MASTER-INVENTARIO.md")}
            .Any(p=>string.Equals(Path.GetFullPath(p),target,StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Saida nao pode sobrescrever as fontes.");
        var expected=Serialize(Analyze(root,registry,input));
        if(check)
        {
            if(!File.Exists(output)||File.ReadAllText(output).Replace("\r\n","\n")!=expected)
                throw new InvalidOperationException("Revisao de desempenho ausente ou desatualizada.");
        }
        else ImprovementRegistry.WriteAtomically(output,expected);
    }
}
