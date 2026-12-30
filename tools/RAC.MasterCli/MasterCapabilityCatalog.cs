using System.Text;
using System.Text.Json;

namespace RAC.MasterCli;

// 43.02 - Inventario de referencias tecnicas; nao instancia nem autoriza componentes.
public static class MasterCapabilityCatalog
{
    public sealed record CatalogEntry(string id,string categoria,string nome,
        string arquivoFonte,string origem,string estadoVerificacao,
        string criterioAceite,bool homologado,bool tradingAutorizado);
    public sealed record CatalogReport(int schemaVersion,string modo,string politica,
        int total,int estrategias,int modelos,int ferramentas,int homologados,
        CatalogEntry[] itens);

    private sealed record CatalogDefinition(string Id,string Categoria,string Nome,string Arquivo);

    private static readonly CatalogDefinition[] Definitions =
    [
        new("CAT-EST-001","ESTRATEGIA","Avaliador de estrategias","src/RAC.Application/RacStrategyEvaluator.cs"),
        new("CAT-EST-002","ESTRATEGIA","Candidatos de estrategias de pesquisa","src/RAC.Application/ResearchStrategyCandidates.cs"),
        new("CAT-EST-003","ESTRATEGIA","Comparacao shadow PAPER","src/RAC.Application/PaperStrategyShadowComparison.cs"),
        new("CAT-EST-004","ESTRATEGIA","Walk-forward PAPER","src/RAC.Application/PaperStrategyWalkForward.cs"),
        new("CAT-MOD-001","MODELO","Catalogo da engine de pesquisa","src/RAC.Application/ResearchEngineCatalog.cs"),
        new("CAT-MOD-002","MODELO","Ranking de estrategias","src/RAC.Application/GabrielStrategyRanking.cs"),
        new("CAT-FER-001","FERRAMENTA","Catalogo de fontes financeiras","src/RAC.Application/ValidationChain/FinancialSourceCatalog.cs"),
        new("CAT-FER-002","FERRAMENTA","CLI de catalogo de pesquisa","src/RAC.HistoryResearch/ResearchStrategyCatalogCli.cs"),
        new("CAT-FER-003","FERRAMENTA","Persistencia de catalogo de pesquisa","src/RAC.Infrastructure/ResearchStrategyCatalogStore.cs")
    ];

    public static CatalogReport Analyze(string root)
    {
        var ids=new HashSet<string>(StringComparer.Ordinal);
        var entries=new List<CatalogEntry>();
        foreach(var definition in Definitions)
        {
            if(!ids.Add(definition.Id)) throw new InvalidDataException("ID duplicado no catalogo.");
            string source=definition.Arquivo.Replace('/',Path.DirectorySeparatorChar);
            if(source.Contains("..",StringComparison.Ordinal) ||
               !File.Exists(Path.Combine(root,source)))
                throw new FileNotFoundException("Arquivo-fonte de catalogo ausente.",source);
            entries.Add(new CatalogEntry(definition.Id,definition.Categoria,definition.Nome,
                definition.Arquivo,"CODIGO_FONTE_EXISTENTE","REVISAO_HUMANA_PENDENTE",
                "Revisar codigo, testes e evidencias; homologar separadamente em ambiente isolado.",
                false,false));
        }
        return new CatalogReport(1,"SOMENTE_LEITURA",
            "Catalogo de referencias tecnicas existentes; presenca de codigo nao e homologacao, recomendacao de investimento ou autorizacao para operar.",
            entries.Count,
            entries.Count(e=>e.categoria=="ESTRATEGIA"),
            entries.Count(e=>e.categoria=="MODELO"),
            entries.Count(e=>e.categoria=="FERRAMENTA"),
            0,entries.ToArray());
    }

    public static string Serialize(CatalogReport report)=>
        JsonSerializer.Serialize(report,new JsonSerializerOptions {
            WriteIndented=true,NewLine="\n",
            Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        })+"\n";

    public static void Generate(string root,string output,bool check=false)
    {
        var expected=Serialize(Analyze(root));
        if(check)
        {
            if(!File.Exists(output)||File.ReadAllText(output,Encoding.UTF8)!=expected)
                throw new InvalidOperationException("Catalogo 43.02 ausente ou desatualizado.");
        }
        else ImprovementRegistry.WriteAtomically(output,expected);
    }
}
