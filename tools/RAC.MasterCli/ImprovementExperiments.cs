using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

// 44.07: evaluates declared evidence only; never runs an experiment or activates a change.
public static class ImprovementExperiments
{
    public sealed record Criterion(string indicador,string unidade,string comparador,decimal limite,decimal toleranciaReproducao);
    public sealed record Run(string id,string ambiente,DateOnly data,string executor,string versao,
        string hashEntrada,string hashConfiguracao,string referencia,decimal? resultado,
        bool? isolamentoDeclarado,bool? ordemEnviada,bool? alteracaoExterna);
    public sealed record IndependentReview(string revisor,DateOnly data,string parecer,string referencia,string[] execucoesRevisadas);
    public sealed record Experiment(string id,string requisito,string? proposta,string titulo,string hipotese,
        string responsavel,DateOnly dataPlano,string protocolo,string isolamento,string criterioInterrupcao,
        string planoReversao,Criterion criterio,Run[] execucoes,IndependentReview? revisao);
    public sealed record Input(int schemaVersion,DateOnly dataReferencia,Experiment[] experimentos);
    public sealed record Item(Experiment experimento,string estado,string[] pendencias,int execucoesLaboratorio,
        int execucoesPaper,bool reproducibilidadeDeclarada,bool criterioAtendidoDeclarado,bool revisaoIndependenteDeclarada,
        bool evidenciaVerificada,bool homologadoPaper,bool ativacaoAutorizada,bool revisaoHumanaObrigatoria);
    public sealed record Report(int schemaVersion,string modo,string politica,DateOnly dataReferencia,
        int total,int bloqueados,int pacotesDeclaradosParaRevisao,Item[] itens);

    private static readonly Regex InventoryId=new(@"^- \[[ xX]\] \*\*(\d{2}(?:\.\d{2})+)\*\*",RegexOptions.Compiled);
    private static readonly JsonSerializerOptions StrictJson=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    private static bool Missing(string? s)=>string.IsNullOrWhiteSpace(s);
    private static bool Match(string? s,string regex)=>s is not null&&Regex.IsMatch(s,regex);
    private static bool SameActor(string a,string b)=>string.Equals(a.Trim(),b.Trim(),StringComparison.OrdinalIgnoreCase);
    private static bool Meets(Criterion c,decimal? value)=>value is not null&&
        (c.comparador=="MAXIMO"?value.Value<=c.limite:value.Value>=c.limite);

    public static Report Analyze(string registry,string inventory,string input)
    {
        if(!File.Exists(registry)||!File.Exists(inventory)||!File.Exists(input))
            throw new FileNotFoundException("Registro, inventario ou experimentos ausentes.");
        if(string.IsNullOrWhiteSpace(File.ReadAllText(registry)))
            throw new InvalidDataException("Registro vazio.");
        var proposals=new Dictionary<string,Improvement>(StringComparer.Ordinal);
        foreach(var p in ImprovementRegistry.Read(registry))
            if(p is null||!Match(p.Id,@"\AMEL-\d{6}\z")||!proposals.TryAdd(p.Id,p))
                throw new InvalidDataException("Proposta invalida ou duplicada.");
        var requirements=new HashSet<string>(StringComparer.Ordinal);
        foreach(var l in File.ReadLines(inventory))
        {
            var m=InventoryId.Match(l);
            if(m.Success&&!requirements.Add(m.Groups[1].Value)) throw new InvalidDataException("Requisito duplicado.");
        }
        if(requirements.Count==0) throw new InvalidDataException("Inventario sem requisitos.");
        var source=JsonSerializer.Deserialize<Input>(File.ReadAllText(input),StrictJson)
            ??throw new InvalidDataException("Experimentos invalidos.");
        if(source.schemaVersion!=1||source.dataReferencia==default||source.experimentos is null)
            throw new InvalidDataException("Schema ou data de referencia invalida.");
        var ids=new HashSet<string>(StringComparer.Ordinal);
        var items=new List<Item>();
        foreach(var e in source.experimentos)
        {
            if(e is null||!Match(e.id,@"\AEXP-\d{6}\z")||!ids.Add(e.id)||!requirements.Contains(e.requisito)
                ||new[]{e.titulo,e.hipotese,e.responsavel,e.protocolo,e.isolamento,e.criterioInterrupcao,e.planoReversao}.Any(Missing)
                ||e.dataPlano==default||e.dataPlano>source.dataReferencia||e.criterio is null||e.execucoes is null)
                throw new InvalidDataException("Plano de experimento invalido ou duplicado.");
            if(e.proposta is not null&&(!proposals.TryGetValue(e.proposta,out var p)
                ||(!Missing(p.Requirement)&&p.Requirement!=e.requisito)))
                throw new InvalidDataException("Vinculo MEL invalido.");
            var c=e.criterio;
            if(Missing(c.indicador)||Missing(c.unidade)||c.comparador is not ("MAXIMO" or "MINIMO")||c.toleranciaReproducao<0)
                throw new InvalidDataException("Criterio de sucesso invalido.");
            var runs=new HashSet<string>(StringComparer.Ordinal);
            foreach(var r in e.execucoes)
            {
                if(r is null||!Match(r.id,@"\ARUN-\d{6}\z")||!runs.Add(r.id)
                    ||r.ambiente is not ("LABORATORIO" or "PAPER")||r.data<e.dataPlano||r.data>source.dataReferencia
                    ||new[]{r.executor,r.versao,r.referencia}.Any(Missing)
                    ||!Match(r.hashEntrada,@"\A[0-9a-fA-F]{64}\z")||!Match(r.hashConfiguracao,@"\A[0-9a-fA-F]{64}\z"))
                    throw new InvalidDataException("Execucao invalida, duplicada ou fora dos ambientes permitidos.");
            }
            var lab=e.execucoes.Where(r=>r.ambiente=="LABORATORIO").ToArray();
            var paper=e.execucoes.Where(r=>r.ambiente=="PAPER").ToArray();
            bool safety=e.execucoes.Any(r=>r.isolamentoDeclarado!=true||r.ordemEnviada!=false||r.alteracaoExterna!=false);
            bool sameVersion=e.execucoes.Length>0&&e.execucoes.All(r=>
                r.versao==e.execucoes[0].versao&&string.Equals(r.hashConfiguracao,e.execucoes[0].hashConfiguracao,StringComparison.OrdinalIgnoreCase));
            // Lab replays must share input and config, have two distinct records, and fit the predeclared tolerance.
            bool reproduced=lab.Length>=2&&lab.All(r=>r.resultado.HasValue
                &&string.Equals(r.hashEntrada,lab[0].hashEntrada,StringComparison.OrdinalIgnoreCase))
                &&sameVersion&&lab.Max(r=>r.resultado!.Value)-lab.Min(r=>r.resultado!.Value)<=c.toleranciaReproducao;
            bool allMeasured=e.execucoes.Length>0&&e.execucoes.All(r=>r.resultado.HasValue);
            bool criteria=allMeasured&&e.execucoes.All(r=>Meets(c,r.resultado));
            bool failure=e.execucoes.Any(r=>r.resultado.HasValue&&!Meets(c,r.resultado));
            bool sequence=paper.Length==0||(lab.Length>=2&&paper.All(r=>r.data>=lab.Max(l=>l.data)));
            bool independent=false;
            bool rejected=false;
            if(e.revisao is { } review)
            {
                if(Missing(review.revisor)||Missing(review.referencia)||review.parecer is not ("ACEITE_DECLARADO" or "REJEITADO")
                    ||review.data<e.dataPlano||review.data>source.dataReferencia||review.execucoesRevisadas is null
                    ||review.execucoesRevisadas.Any(id=>id is null||!runs.Contains(id))
                    ||review.execucoesRevisadas.Distinct(StringComparer.Ordinal).Count()!=review.execucoesRevisadas.Length)
                    throw new InvalidDataException("Revisao invalida.");
                rejected=review.parecer=="REJEITADO";
                independent=!rejected&&e.execucoes.Length>0
                    &&!SameActor(review.revisor,e.responsavel)&&e.execucoes.All(r=>!SameActor(review.revisor,r.executor)&&review.data>=r.data)
                    &&review.execucoesRevisadas.Length==runs.Count;
            }
            var gaps=new List<string>();
            if(safety) gaps.Add("INTERROMPER_E_INVESTIGAR_SEGURANCA");
            if(lab.Length<2) gaps.Add("REGISTRAR_DUAS_REPRODUCOES_LABORATORIO");
            if(!allMeasured) gaps.Add("REGISTRAR_RESULTADOS");
            if(lab.Length>=2&&!reproduced) gaps.Add("RECONCILIAR_REPRODUTIBILIDADE");
            if(failure) gaps.Add("CRITERIO_DE_SUCESSO_NAO_ATINGIDO");
            if(paper.Length==0) gaps.Add("EVIDENCIA_PAPER_PENDENTE");
            if(!sequence) gaps.Add("LABORATORIO_DEVE_PRECEDER_PAPER");
            if(!independent) gaps.Add("REVISAO_INDEPENDENTE_PENDENTE");
            if(rejected) gaps.Add("PARECER_REJEITADO");
            bool blocked=safety||failure||rejected||!sequence||(e.execucoes.Length>1&&!sameVersion);
            if(e.execucoes.Length>1&&!sameVersion) gaps.Add("VERSAO_OU_CONFIGURACAO_DIVERGENTE");
            string status=blocked?"BLOQUEADO":e.execucoes.Length==0?"PLANEJADO":
                gaps.Count==0?"PACOTE_DECLARADO_PARA_REVISAO":"EVIDENCIAS_PENDENTES";
            items.Add(new Item(e,status,gaps.ToArray(),lab.Length,paper.Length,reproduced,criteria,independent,
                false,false,false,true));
        }
        var ordered=items.OrderBy(i=>i.experimento.id,StringComparer.Ordinal).ToArray();
        return new Report(1,"SOMENTE_LEITURA",
            "Avalia declaracoes, nao executa testes, nao verifica identidade ou conteudo de evidencias, nao homologa PAPER nem autoriza ativacao, ordens ou alteracoes externas.",
            source.dataReferencia,ordered.Length,ordered.Count(i=>i.estado=="BLOQUEADO"),
            ordered.Count(i=>i.estado=="PACOTE_DECLARADO_PARA_REVISAO"),ordered);
    }

    public static string Serialize(Report report)=>JsonSerializer.Serialize(report,ImprovementRegistry.JsonOptions).Replace("\r\n","\n")+"\n";

    public static void Generate(string registry,string inventory,string input,string output,bool check=false)
    {
        string target=Path.GetFullPath(output);
        if(new[]{registry,inventory,input}.Any(p=>string.Equals(Path.GetFullPath(p),target,StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Saida nao pode sobrescrever as fontes.");
        var expected=Serialize(Analyze(registry,inventory,input));
        if(check)
        {
            if(!File.Exists(output)||File.ReadAllText(output).Replace("\r\n","\n")!=expected)
                throw new InvalidOperationException("Relatorio de experimentos ausente ou desatualizado.");
        }
        else ImprovementRegistry.WriteAtomically(output,expected);
    }
}
