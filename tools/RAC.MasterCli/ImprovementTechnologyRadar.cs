using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

// 44.05: offline observation intake, not a downloader or an adoption decision.
public static class ImprovementTechnologyRadar
{
    public sealed record Observation(string id,string categoria,string nome,string requisito,
        string tipoFonte,string fonte,DateOnly observadoEm,DateOnly? revisarAte,
        string achado,string proposta,string? versao,string? licenca,
        decimal? custoInicialBrl,decimal? custoExternoMensalBrl,bool? execucaoLocal,
        string? criterioAceite,string[]? catalogoRelacionado);
    public sealed record RadarInput(int schemaVersion,DateOnly dataReferencia,Observation[] observacoes);
    public sealed record RadarItem(Observation observacao,string estado,string[] pendencias,
        string[] restricoes,bool fonteVerificada,bool revisaoHumanaObrigatoria,bool aprovado,bool instalacaoAutorizada);
    public sealed record RadarReport(int schemaVersion,string modo,string politica,DateOnly dataReferencia,
        int total,int comPendencias,int comRestricoes,int expirados,int paraRevisaoHumana,RadarItem[] itens);
    private static readonly HashSet<string> Categories=new(StringComparer.Ordinal)
        {"TECNOLOGIA","MODELO_LOCAL","MERCADO","REGULATORIO"};
    private static readonly Regex InventoryId=new(@"^- \[[ xX]\] \*\*(\d{2}(?:\.\d{2})+)\*\*",RegexOptions.Compiled);
    private static bool Missing(string? value)=>string.IsNullOrWhiteSpace(value);

    public static RadarReport Analyze(string root,string input,string inventory)
    {
        if(!File.Exists(input)||!File.Exists(inventory))
            throw new FileNotFoundException("Observacoes ou inventario ausente.");
        var data=JsonSerializer.Deserialize<RadarInput>(File.ReadAllText(input))
            ??throw new InvalidDataException("Radar invalido.");
        if(data.schemaVersion!=1||data.dataReferencia==default||data.observacoes is null)
            throw new InvalidDataException("Schema ou data de referencia invalida.");
        var ids=new HashSet<string>(StringComparer.Ordinal);
        var requirements=new HashSet<string>(StringComparer.Ordinal);
        foreach(var line in File.ReadLines(inventory))
        {
            var match=InventoryId.Match(line);
            if(match.Success&&!requirements.Add(match.Groups[1].Value))
                throw new InvalidDataException("ID canonico duplicado.");
        }
        if(requirements.Count==0) throw new InvalidDataException("Inventario sem requisitos.");
        // Read the existing capability catalog from known source files, not from an editable report.
        var catalog=MasterCapabilityCatalog.Analyze(root).itens.Select(x=>x.id).ToHashSet(StringComparer.Ordinal);
        var result=new List<RadarItem>();
        foreach(var item in data.observacoes)
        {
            if(item is null||item.id is null||!Regex.IsMatch(item.id,@"\ARAD-\d{6}\z")||!ids.Add(item.id)
                ||!Categories.Contains(item.categoria)||Missing(item.nome)||!requirements.Contains(item.requisito)
                ||Missing(item.achado)||Missing(item.proposta)||Missing(item.fonte)
                ||item.observadoEm==default||item.observadoEm>data.dataReferencia
                ||item.revisarAte<item.observadoEm||item.custoInicialBrl<0||item.custoExternoMensalBrl<0)
                throw new InvalidDataException("Observacao incompleta, duplicada ou invalida.");
            if(item.tipoFonte=="PLANO_INTERNO")
            {
                if(!Regex.IsMatch(item.fonte,@"\Adocs/[A-Za-z0-9_-]+\.md\z")
                    ||!File.Exists(Path.Combine(root,item.fonte)))
                    throw new InvalidDataException("Documento interno inexistente ou caminho invalido.");
            }
            else if(item.tipoFonte=="URL_HTTPS")
            {
                if(!Uri.TryCreate(item.fonte,UriKind.Absolute,out var uri)||uri.Scheme!=Uri.UriSchemeHttps
                    ||Missing(uri.Host)||!string.IsNullOrEmpty(uri.UserInfo))
                    throw new InvalidDataException("Referencia HTTPS invalida.");
            }
            else throw new InvalidDataException("Tipo de fonte invalido.");
            var related=item.catalogoRelacionado??[];
            if(related.Any(id=>id is null||!catalog.Contains(id))||related.Distinct(StringComparer.Ordinal).Count()!=related.Length)
                throw new InvalidDataException("Referencia ao catalogo invalida ou duplicada.");

            var gaps=new List<string>();
            var restrictions=new List<string>();
            if(item.revisarAte is null) gaps.Add("DEFINIR_VALIDADE");
            if(item.tipoFonte=="PLANO_INTERNO") gaps.Add("OBTER_FONTE_PRIMARIA_ATUAL");
            if(Missing(item.criterioAceite)) gaps.Add("DEFINIR_CRITERIO_ACEITE");
            if(item.categoria is "TECNOLOGIA" or "MODELO_LOCAL")
            {
                if(Missing(item.versao)) gaps.Add("IDENTIFICAR_VERSAO");
                if(Missing(item.licenca)) gaps.Add("CONFIRMAR_LICENCA");
                if(item.custoInicialBrl is null||item.custoExternoMensalBrl is null) gaps.Add("CONFIRMAR_CUSTOS_EXTERNOS");
                if(item.execucaoLocal is null) gaps.Add("CONFIRMAR_EXECUCAO_LOCAL");
                if(item.custoInicialBrl>0||item.custoExternoMensalBrl>0) restrictions.Add("CUSTO_EXTERNO_DECLARADO");
                if(item.execucaoLocal==false) restrictions.Add("EXECUCAO_NAO_LOCAL");
            }
            bool expired=item.revisarAte<data.dataReferencia;
            if(expired) restrictions.Add("VALIDADE_EXPIRADA");
            string state=expired?"EVIDENCIA_EXPIRADA":
                restrictions.Count>0?"RESTRICOES_DECLARADAS":gaps.Count>0?"INFORMACOES_PENDENTES":"PRONTA_PARA_REVISAO_HUMANA";
            result.Add(new RadarItem(item,state,gaps.ToArray(),restrictions.ToArray(),false,true,false,false));
        }
        var items=result.OrderBy(i=>i.observacao.id,StringComparer.Ordinal).ToArray();
        return new RadarReport(1,"SOMENTE_LEITURA",
            "Radar documental: fontes e custos declarados, sem verificacao externa. Validade relativa a data de referencia explicita. Nenhuma consulta de rede, instalacao, compra, alteracao de politica ou operacao financeira autorizada.",
            data.dataReferencia,items.Length,items.Count(i=>i.pendencias.Length>0),items.Count(i=>i.restricoes.Length>0),
            items.Count(i=>i.estado=="EVIDENCIA_EXPIRADA"),items.Count(i=>i.estado=="PRONTA_PARA_REVISAO_HUMANA"),items);
    }

    public static string Serialize(RadarReport report)=>
        JsonSerializer.Serialize(report,ImprovementRegistry.JsonOptions).Replace("\r\n","\n")+"\n";

    public static void Generate(string root,string input,string inventory,string output,bool check=false)
    {
        string target=Path.GetFullPath(output);
        if(new[]{input,inventory}.Any(p=>string.Equals(Path.GetFullPath(p),target,StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Saida nao pode sobrescrever as fontes.");
        var report=Analyze(root,input,inventory);
        var protectedFiles=report.itens.Where(i=>i.observacao.tipoFonte=="PLANO_INTERNO")
            .Select(i=>Path.Combine(root,i.observacao.fonte))
            .Concat(MasterCapabilityCatalog.Analyze(root).itens.Select(i=>Path.Combine(root,i.arquivoFonte)));
        if(protectedFiles.Any(p=>string.Equals(Path.GetFullPath(p),target,StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Saida nao pode sobrescrever documentos ou codigo de origem.");
        string expected=Serialize(report);
        if(check)
        {
            if(!File.Exists(output)||File.ReadAllText(output).Replace("\r\n","\n")!=expected)
                throw new InvalidOperationException("Radar ausente ou desatualizado.");
        }
        else ImprovementRegistry.WriteAtomically(output,expected);
    }
}
