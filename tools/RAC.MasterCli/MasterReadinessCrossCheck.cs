using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

// Cross-checks the existing read-only producers. Documentary consistency never
// implies independent technical evidence, acceptance, maturity, or authorization.
public static class MasterReadinessCrossCheck
{
    private const int MaxRequirements=10000;
    private const int MaxCatalogEntries=1000;
    public sealed record Reports(MasterAudit.AuditReport Audit,MasterGapBacklog.BacklogReport Backlog,
        MasterRequirementProgress.ProgressReport Progress,MasterPriorityReview.ReviewReport Priority,
        MasterMaturityAssessment.MaturityReport Maturity,MasterCapabilityCatalog.CatalogReport Catalog,
        MasterValueScorecard.ScoreReport Scorecard);
    public sealed record Assessment(string Status,bool DocumentaryConsistent,IReadOnlyList<string> Issues,
        int RequirementCount,int MarkedChecklistCount,int MappedCodeAndTestsCount,string? EvidenceSha256)
    {
        public bool AcceptanceVerified=>false;
        public bool ReadinessEstablished=>false;
        public int HighestHomologatedLevel=>0;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Reports ReadReports(string root)=>new(MasterAudit.Analyze(root),MasterGapBacklog.Analyze(root),
        MasterRequirementProgress.Analyze(root),MasterPriorityReview.Analyze(root),MasterMaturityAssessment.Analyze(root),
        MasterCapabilityCatalog.Analyze(root),MasterValueScorecard.Analyze(root));

    public static Assessment Assess(Reports reports)
    {
        ArgumentNullException.ThrowIfNull(reports);
        var issues=new SortedSet<string>(StringComparer.Ordinal);
        Assessment Block()=>new("DOCUMENTARY_INCONSISTENT",false,Array.AsReadOnly(issues.ToArray()),0,0,0,null);
        var (a,b,p,r,m,c,s)=reports;
        if(a is null||b is null||p is null||r is null||m is null||c is null||s is null||a.resumo is null)
        {issues.Add("MISSING_REPORT");return Block();}
        if(new[]{a.schemaVersion,b.schemaVersion,p.schemaVersion,r.schemaVersion,m.schemaVersion,c.schemaVersion,s.schemaVersion}.Any(v=>v!=1)||
            new[]{a.modo,b.modo,p.modo,r.modo,m.modo,c.modo,s.modo}.Any(v=>v!="SOMENTE_LEITURA"))
            issues.Add("UNSUPPORTED_SCHEMA_OR_MODE");
        const string Inventory="docs/RAC-MASTER-INVENTARIO.md";
        if(a.fonte!=Inventory||b.fonte!=Inventory||p.fonte!=Inventory||r.fonte!="docs/RAC-MASTER-LACUNAS.json")
            issues.Add("SOURCE_MISMATCH");

        var audit=Index(a.requisitos,x=>x.id,MaxRequirements,true);
        var backlog=Index(b.requisitos,x=>x.id,MaxRequirements,true);
        var progress=Index(p.requisitos,x=>x.id,MaxRequirements,true);
        var priority=Index(r.revisoes,x=>x.id,MaxRequirements,true);
        var catalog=Index(c.itens,x=>x.id,MaxCatalogEntries,false);
        if(audit is null||backlog is null||progress is null||priority is null||catalog is null)
        {issues.Add("INVALID_OR_DUPLICATE_IDS");return Block();}
        var ids=audit.Keys.ToHashSet(StringComparer.Ordinal);
        if(!ids.SetEquals(backlog.Keys)||!ids.SetEquals(progress.Keys)||!ids.SetEquals(priority.Keys))
        {issues.Add("REQUIREMENT_ID_SET_MISMATCH");return Block();}
        var total=ids.Count;
        var marked=audit.Values.Count(x=>x.checklist=="MARCADO");
        if(backlog.Values.Any(x=>x.codigo is null||x.testes is null||x.evidencias is null||
            x.lacunas is null||x.possiveisDuplicidades is null||x.dependenciasSugeridas is null||
            x.dependenciasSugeridas.Any(h=>h is null))||
            audit.Values.Any(x=>x.evidencias is null||x.evidencias.Any(e=>e is null))||
            priority.Values.Any(x=>x.pendencias is null))
        {issues.Add("MISSING_REQUIREMENT_METADATA");return Block();}
        var mapped=backlog.Values.Count(x=>x.codigo.Length>0&&x.testes.Length>0);
        foreach(var id in ids)
        {
            var old=audit[id];var gap=backlog[id];var state=progress[id];var review=priority[id];
            var paths=old.evidencias.Select(e=>e.path).Distinct(StringComparer.OrdinalIgnoreCase);
            if(old.etapa!=int.Parse(id[..2],System.Globalization.CultureInfo.InvariantCulture)||
                old.checklist is not ("MARCADO" or "NAO_MARCADO")||
                old.descricao!=gap.descricao||old.etapa!=state.etapa||old.checklist!=state.checklist||
                old.classificacao!=state.classificacaoDocumental||
                !Same(paths,gap.evidencias)||!Same(paths,state.evidenciasDocumentais)||
                !Same(gap.codigo,state.codigoMapeado)||!Same(gap.testes,state.testesMapeados)||
                !Same(gap.lacunas,state.lacunas)||review.prioridadeAtual!=gap.prioridadeProposta)
                issues.Add("REQUIREMENT_METADATA_MISMATCH:"+id);
            var expected=gap.codigo.Length>0&&gap.testes.Length>0?"CODIGO_E_TESTES_MAPEADOS_NAO_VERIFICADOS":
                gap.codigo.Length>0?"SOMENTE_CODIGO_MAPEADO":gap.testes.Length>0?"SOMENTE_TESTES_MAPEADOS":"SEM_MAPEAMENTO_TECNICO";
            var historical=id=="23.24"&&gap.codigo.Length>0&&gap.testes.Length==24&&
                state.maturidadeTecnica=="EVIDENCIA_HISTORICA_DE_TESTES_EXECUTADOS";
            if((state.maturidadeTecnica!=expected&&!historical)||state.estado!=state.maturidadeTecnica||
                string.IsNullOrWhiteSpace(state.fundamentoMaturidade)||
                (old.classificacao=="CODIGO_E_TESTE_MAPEADOS_REVISAR")!=(gap.codigo.Length>0&&gap.testes.Length>0))
                issues.Add("TECHNICAL_STATE_MISMATCH:"+id);
            if(!old.requerRevisaoHumana||gap.aprovado||!gap.revisaoHumanaObrigatoria||
                gap.estadoVerificacao!="REVISAO_PENDENTE"||state.homologado||!state.requerRevisaoHumana||
                review.aprovado||!review.decisaoHumanaObrigatoria||review.beneficioRealizado!="NAO_COMPROVADO"||
                review.evidenciaBeneficio!="NAO_APRESENTADA"||review.recomendacao!="REVISAR")
                issues.Add("UNVERIFIED_APPROVAL_OR_BENEFIT:"+id);
        }
        var summary=a.resumo;
        int Classified(string status)=>audit.Values.Count(x=>x.classificacao==status);
        if(summary.total!=total||summary.checklistMarcado!=marked||summary.checklistNaoMarcado!=total-marked||
            summary.comReferenciasDeCodigo!=Classified("CODIGO_REFERENCIADO_REVISAR")||
            summary.comMencoesIdEmCodigo!=Classified("MENCAO_CODIGO_REVISAR")||
            summary.comDocumentacaoReferenciada!=Classified("DOCUMENTACAO_REFERENCIADA_REVISAR")||
            summary.semReferenciasDiretas!=Classified("SEM_EVIDENCIA_DIRETA")+Classified("CHECKLIST_MARCADO_SEM_HOMOLOGACAO_VERIFICADA")||
            summary.comCodigoETesteMapeados!=mapped||
            summary.comReferenciasDeCodigo+summary.comMencoesIdEmCodigo+summary.comDocumentacaoReferenciada+
                summary.semReferenciasDiretas+summary.comCodigoETesteMapeados!=total||
            summary.revisaoPendente!=total||summary.comprovadosHomologados!=0||
            b.total!=total||b.comMapeamentoTecnico!=mapped||b.semMapeamentoTecnico!=total-mapped||
            p.totalRequisitos!=total||p.checklistMarcado!=marked||p.codigoETestesMapeados!=mapped||
            p.homologados!=0||p.percentualGlobalDisponivel||r.total!=total||r.semBeneficioComprovado!=total||
            r.semPrioridadeValidada!=priority.Values.Count(x=>x.prioridadeAtual=="NAO_DEFINIDA"))
            issues.Add("SUMMARY_MISMATCH");

        var levels=m.niveis;
        if(m.nivelHomologado!=0||m.totalRequisitos!=total||m.requisitosComAceiteComprovado!=0||
            m.requisitosSemRevisaoConcluida!=total||m.evidenciasPendenteVerificacao!=total||
            levels is null||levels.Length!=8||levels.Any(x=>x is null)||
            !levels.Select(x=>x.nivel).ToHashSet().SetEquals(Enumerable.Range(1,8))||
            levels.Any(x=>x.homologado||x.status!="SEM_HOMOLOGACAO_VERIFICADA"||
                x.nome!=MasterMaturityAssessment.Levels[x.nivel-1].nome||
                !Same(x.criteriosPendentes,MasterMaturityAssessment.Levels[x.nivel-1].criteriosObrigatorios)))
            issues.Add("MATURITY_MISMATCH");

        var entries=catalog.Values;
        if(c.total!=entries.Count||c.homologados!=0||
            c.estrategias!=entries.Count(x=>x.categoria=="ESTRATEGIA")||
            c.modelos!=entries.Count(x=>x.categoria=="MODELO")||c.ferramentas!=entries.Count(x=>x.categoria=="FERRAMENTA")||
            c.estrategias+c.modelos+c.ferramentas!=entries.Count||
            entries.Any(x=>x.homologado||x.tradingAutorizado||x.estadoVerificacao!="REVISAO_HUMANA_PENDENTE"||
                x.origem!="CODIGO_FONTE_EXISTENTE"||string.IsNullOrWhiteSpace(x.arquivoFonte)))
            issues.Add("CATALOG_MISMATCH");

        // Recalculate the numeric meaning of schema-1 scorecard metrics; labels are
        // schema keys in the existing producer, not approval signals.
        var expectedMetrics=new Dictionary<string,(int? Num,int? Den,string Source)>(StringComparer.Ordinal)
        {
            ["Requisitos com vinculo tecnico de codigo e testes"]=(mapped,total,"RAC-MASTER-LACUNAS.json"),
            ["Requisitos sem codigo mapeado"]=(backlog.Values.Count(x=>x.codigo.Length==0),total,"RAC-MASTER-LACUNAS.json"),
            ["Requisitos sem testes mapeados"]=(backlog.Values.Count(x=>x.testes.Length==0),total,"RAC-MASTER-LACUNAS.json"),
            ["Requisitos com sugestoes de duplicidade"]=(backlog.Values.Count(x=>x.possiveisDuplicidades.Length>0),total,"RAC-MASTER-LACUNAS.json"),
            ["Requisitos sem responsavel atribuido"]=(backlog.Values.Count(x=>x.responsavel=="NAO_ATRIBUIDO"),total,"RAC-MASTER-LACUNAS.json"),
            ["Requisitos sem estimativa"]=(backlog.Values.Count(x=>x.estimativa=="NAO_ESTIMADA"),total,"RAC-MASTER-LACUNAS.json"),
            ["Requisitos com dependencias sugeridas nao confirmadas"]=(backlog.Values.Count(x=>x.dependenciasSugeridas.Any(h=>!h.confirmada)),total,"RAC-MASTER-LACUNAS.json"),
            ["Requisitos com revisao humana pendente"]=(total,total,"RAC-MASTER-AUDITORIA.json"),
            ["Itens marcados no checklist"]=(marked,total,"RAC-MASTER-INVENTARIO.md"),
            ["Requisitos nao marcados no inventario"]=(total-marked,total,"RAC-MASTER-INVENTARIO.md"),
            ["Requisitos homologados com evidencia independente"]=(0,total,"RAC-MASTER-AUDITORIA.json"),
            ["Beneficios realizados comprovados"]=(null,null,"RAC-MASTER-REVISAO-PRIORIDADES.json"),
            ["Requisitos sem beneficio comprovado nesta revisao"]=(total,total,"RAC-MASTER-REVISAO-PRIORIDADES.json"),
            ["Consumo operacional e custo de infraestrutura"]=(null,null,"SEM_FONTE_MEDIDA"),
            ["Continuidade e recuperacao homologadas"]=(null,null,"RAC-MASTER-MATURIDADE.json"),
            ["Referencias de catalogo nao homologadas"]=(entries.Count,entries.Count,"RAC-MASTER-CATALOGO.json")
        };
        var metrics=Index(s.indicadores,x=>x.indicador,100,false);
        if(s.requisitos!=total||s.requisitosHomologados!=0||s.autorizaOperacoesFinanceiras||
            s.avaliacaoGeral!="EVIDENCIAS_PENDENTES"||metrics is null||
            !metrics.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(expectedMetrics.Keys)||
            metrics.Any(pair=>
            {
                var actual=pair.Value;var expected=expectedMetrics[pair.Key];
                return actual.numerador!=expected.Num||actual.denominador!=expected.Den||actual.fonte!=expected.Source||
                    (expected.Num.HasValue?actual.estado!="CONTAGEM_DOCUMENTAL":
                    actual.estado is not ("SEM_EVIDENCIA_INDEPENDENTE" or "SEM_MEDICAO_HOMOLOGADA"));
            }))
            issues.Add("SCORECARD_MISMATCH");

        if(issues.Count>0)return Block();
        var ordered=reports with{
            Audit=a with{requisitos=audit.Values.OrderBy(x=>x.id,StringComparer.Ordinal).ToArray()},
            Backlog=b with{requisitos=backlog.Values.OrderBy(x=>x.id,StringComparer.Ordinal).ToArray()},
            Progress=p with{requisitos=progress.Values.OrderBy(x=>x.id,StringComparer.Ordinal).ToArray()},
            Priority=r with{revisoes=priority.Values.OrderBy(x=>x.id,StringComparer.Ordinal).ToArray()},
            Maturity=m with{niveis=levels!.OrderBy(x=>x.nivel).ToArray()},
            Catalog=c with{itens=entries.OrderBy(x=>x.id,StringComparer.Ordinal).ToArray()},
            Scorecard=s with{indicadores=metrics!.Values.OrderBy(x=>x.indicador,StringComparer.Ordinal).ToArray()}};
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {Schema="RAC_MASTER_READINESS_CROSSCHECK_V1",Reports=ordered})));
        return new("DOCUMENTARY_CONSISTENT_REVIEW_PENDING",true,Array.Empty<string>(),total,marked,mapped,digest);
    }

    private static Dictionary<string,T>? Index<T>(T[]? rows,Func<T,string> key,int maximum,bool requirementIds) where T:class
    {
        if(rows is null||rows.Length<1||rows.Length>maximum)return null;
        var result=new Dictionary<string,T>(StringComparer.Ordinal);
        foreach(var row in rows)
        {
            if(row is null)return null;
            var id=key(row);
            if(string.IsNullOrWhiteSpace(id)||id.Length>160||
                (requirementIds&&!Regex.IsMatch(id,@"\A[0-9]{2}(?:\.[0-9]{2})+\z",RegexOptions.CultureInvariant))||
                !result.TryAdd(id,row))return null;
        }
        return result;
    }

    private static bool Same(IEnumerable<string>? a,IEnumerable<string>? b)=>
        a is not null&&b is not null&&a.OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(b.OrderBy(x=>x,StringComparer.Ordinal),StringComparer.Ordinal);
}
