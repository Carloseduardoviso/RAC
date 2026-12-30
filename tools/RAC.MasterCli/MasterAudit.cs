using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

// Auditoria conservadora: arquivos e checklists sao indícios; nao comprovam aceite/homologacao.
public static class MasterAudit
{
    private static readonly Regex Item = new(@"^- \[([ xX])\] \*\*(\d{2}(?:\.\d{2})+)\*\* (.+)$", RegexOptions.Compiled);
    private static readonly Regex Origin = new(@"\s+\(\[origem\]\(([^)]+)\)\)\s*$",RegexOptions.Compiled);
    private static readonly Regex Reference = new(@"(?<!\d)(\d{2}(?:\.\d{2})+)(?!\d)",RegexOptions.Compiled);
    private static readonly Regex FileReference = new(@"(?<file>[A-Za-z0-9_.\-/]+\.(?:cs|md|json|js|ps1))",RegexOptions.Compiled|RegexOptions.IgnoreCase);

    public sealed record Evidence(string path,string tipo,string fundamento);
    public sealed record TechnicalMapping(string id,string[] codigo,string[] testes,string limites);
    public sealed record TechnicalMappingFile(int schemaVersion,string politica,TechnicalMapping[] mapeamentos);
    public sealed record AuditItem(string id, int etapa, string descricao, string origem, string checklist,
        string classificacao, string fundamento, Evidence[] evidencias, bool requerRevisaoHumana);
    public sealed record Summary(int total, int checklistMarcado, int checklistNaoMarcado,
        int comReferenciasDeCodigo, int comMencoesIdEmCodigo, int comDocumentacaoReferenciada, int semReferenciasDiretas,
        int revisaoPendente, int comprovadosHomologados, int comCodigoETesteMapeados);
    public sealed record AuditReport(int schemaVersion,string modo,string politica,string fonte,
        Summary resumo,AuditItem[] requisitos);

    public static AuditReport Analyze(string repoRoot)
    {
        string inventory=Path.Combine(repoRoot,"docs","RAC-MASTER-INVENTARIO.md");
        if(!File.Exists(inventory)) throw new FileNotFoundException("Inventario ausente.",inventory);
        var repoFiles=Directory.EnumerateFiles(repoRoot,"*",SearchOption.AllDirectories)
            .Where(path=>!path.Split(Path.DirectorySeparatorChar).Any(part=>
                part.Equals("bin",StringComparison.OrdinalIgnoreCase)
                ||part.Equals("obj",StringComparison.OrdinalIgnoreCase)
                ||part.Equals(".git",StringComparison.OrdinalIgnoreCase)
                ||part.Equals("node_modules",StringComparison.OrdinalIgnoreCase)))
            .Select(path=>Path.GetRelativePath(repoRoot,path).Replace('\\','/'))
            .ToArray();
        var fileLookup=new HashSet<string>(repoFiles,StringComparer.OrdinalIgnoreCase);
        var technicalMap=LoadTechnicalMappings(repoRoot,fileLookup);
        var codeFiles=repoFiles.Where(path=>
            (path.StartsWith("src/",StringComparison.OrdinalIgnoreCase)
            ||path.StartsWith("tests/",StringComparison.OrdinalIgnoreCase)
            ||path.StartsWith("tools/",StringComparison.OrdinalIgnoreCase))
            &&(path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)
                ||path.EndsWith(".js",StringComparison.OrdinalIgnoreCase)
                ||path.EndsWith(".ps1",StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        // Menção explícita no código é apenas pista rastreável, jamais aceite funcional.
        var inventoryIds=File.ReadLines(inventory,Encoding.UTF8)
            .Select(line=>Item.Match(line)).Where(m=>m.Success)
            .Select(m=>m.Groups[2].Value).ToHashSet(StringComparer.Ordinal);
        var mentions=new Dictionary<string,List<string>>(StringComparer.Ordinal);
        foreach(string rel in codeFiles.OrderBy(f=>f,StringComparer.Ordinal))
        {
            var content=File.ReadAllText(Path.Combine(repoRoot,rel));
            foreach(var id in Reference.Matches(content).Select(m=>m.Groups[1].Value)
                .Where(inventoryIds.Contains).Distinct(StringComparer.Ordinal))
            {
                if(!mentions.TryGetValue(id,out var files)) mentions[id]=files=[];
                if(files.Count<5) files.Add(rel);
            }
        }
        // O texto dos itens e somente fonte documental. Nao inferir implementacao por palavras semelhantes.
        var found=new List<AuditItem>();
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(string line in File.ReadLines(inventory,Encoding.UTF8))
        {
            Match m=Item.Match(line);
            if(!m.Success) continue;
            string id=m.Groups[2].Value;
            if(!ids.Add(id)) throw new InvalidDataException("ID duplicado: "+id);
            string description=m.Groups[3].Value;
            Match source=Origin.Match(description);
            string origin=source.Success ? source.Groups[1].Value : "";
            if(source.Success) description=description[..source.Index];
            string canonicalSource=string.IsNullOrWhiteSpace(origin)?"": "docs/"+origin;
            var evidences=new List<Evidence>();
            if(technicalMap.TryGetValue(id,out var mapping))
            {
                foreach(var mappedSource in mapping.codigo)
                    evidences.Add(new Evidence(mappedSource,"CODIGO_MAPEADO",
                        "Arquivo verificado por caminho; comportamento e aceite requerem revisao."));
                foreach(var test in mapping.testes)
                    evidences.Add(new Evidence(test,"TESTE_MAPEADO",
                        "Teste identificado por caminho; resultado e cobertura exigem validacao independente."));
            }
            if(canonicalSource.Length>0 && fileLookup.Contains(canonicalSource))
                evidences.Add(new Evidence(canonicalSource,"DOCUMENTO_ORIGEM",
                    "Origem de planejamento; nao prova implementacao."));
            // Evidencia direta: referencia a caminho completo, literal, em descricao de origem.
            // Nao usar correspondencia lexical com codigo como prova de requisito concluido.
            var fileCandidates=FileReference.Matches(description).Select(m=>m.Groups["file"].Value)
                .Where(f=> f.Contains('/') || f.Contains('\\') )
                .Select(f=>f.Replace('\\','/').TrimStart('/'))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach(var candidate in fileCandidates)
                if(fileLookup.Contains(candidate) && !string.Equals(candidate,canonicalSource,StringComparison.OrdinalIgnoreCase))
                    evidences.Add(new Evidence(candidate,
                        candidate.StartsWith("docs/",StringComparison.OrdinalIgnoreCase)?"DOCUMENTO":"ARQUIVO_REFERENCIADO",
                        "Caminho explicito existente; exige analise do comportamento."));
            if(mentions.TryGetValue(id,out var mentionFiles))
                foreach(var file in mentionFiles)
                    if(!evidences.Any(e=>string.Equals(e.path,file,StringComparison.OrdinalIgnoreCase)))
                        evidences.Add(new Evidence(file,"MENCAO_ID_EM_CODIGO",
                            "ID literal encontrado em fonte; nao prova comportamento implementado."));
            bool referencedCode=evidences.Any(e=>e.tipo=="ARQUIVO_REFERENCIADO"
                && codeFiles.Contains(e.path,StringComparer.OrdinalIgnoreCase));
            bool directDoc=evidences.Any(e=>e.tipo=="DOCUMENTO");
            string classification=technicalMap.ContainsKey(id)?"CODIGO_E_TESTE_MAPEADOS_REVISAR":
                referencedCode?"CODIGO_REFERENCIADO_REVISAR":
                evidences.Any(e=>e.tipo=="MENCAO_ID_EM_CODIGO")?"MENCAO_CODIGO_REVISAR":
                directDoc?"DOCUMENTACAO_REFERENCIADA_REVISAR":
                m.Groups[1].Value.Equals("x",StringComparison.OrdinalIgnoreCase)
                    ?"CHECKLIST_MARCADO_SEM_HOMOLOGACAO_VERIFICADA":"SEM_EVIDENCIA_DIRETA";
            found.Add(new AuditItem(id,int.Parse(id[..2]),description,origin,
                m.Groups[1].Value.Equals("x",StringComparison.OrdinalIgnoreCase)?"MARCADO":"NAO_MARCADO",
                classification,
                "Classificacao automatica documental; requer inspecao de codigo, testes e homologacao por requisito.",
                evidences.OrderBy(e=>e.path,StringComparer.Ordinal).ToArray(),true));
        }
        if(found.Count==0) throw new InvalidDataException("Inventario sem IDs.");
        foreach(var mappedId in technicalMap.Keys)
            if(!ids.Contains(mappedId))
                throw new InvalidDataException("Mapa referencia ID fora do inventario: "+mappedId);
        var marked=found.Count(e=>e.checklist=="MARCADO");
        var summary=new Summary(found.Count,marked,found.Count-marked,
            found.Count(e=>e.classificacao=="CODIGO_REFERENCIADO_REVISAR"),
            found.Count(e=>e.classificacao=="MENCAO_CODIGO_REVISAR"),
            found.Count(e=>e.classificacao=="DOCUMENTACAO_REFERENCIADA_REVISAR"),
            found.Count(e=>e.classificacao is "SEM_EVIDENCIA_DIRETA" or "CHECKLIST_MARCADO_SEM_HOMOLOGACAO_VERIFICADA"),
            found.Count,0,found.Count(e=>e.classificacao=="CODIGO_E_TESTE_MAPEADOS_REVISAR"));
        return new AuditReport(1,"SOMENTE_LEITURA",
            "Nenhum item e declarado concluido sem evidencia tecnica, testes e homologacao independentes.",
            "docs/RAC-MASTER-INVENTARIO.md",summary,found.ToArray());
    }

    internal static Dictionary<string,TechnicalMapping> LoadTechnicalMappings(string repoRoot,HashSet<string>? fileLookup=null)
    {
        bool Exists(string relativePath) => fileLookup?.Contains(relativePath)
            ?? File.Exists(Path.Combine(repoRoot,relativePath));
        string path=Path.Combine(repoRoot,"docs","RAC-MASTER-MAPEAMENTO-TECNICO.json");
        var mappings=new Dictionary<string,TechnicalMapping>(StringComparer.Ordinal);
        if(!File.Exists(path)) return mappings;
        var data=JsonSerializer.Deserialize<TechnicalMappingFile>(File.ReadAllText(path),
            new JsonSerializerOptions{PropertyNameCaseInsensitive=true})
            ?? throw new InvalidDataException("Mapa tecnico nulo.");
        if(data.schemaVersion!=1 || data.mapeamentos is null)
            throw new InvalidDataException("Mapa tecnico com schema invalido.");
        foreach(var entry in data.mapeamentos)
        {
            if(!Regex.IsMatch(entry.id??"",@"^\d{2}(?:\.\d{2})+$")
                ||entry.codigo is null ||entry.testes is null
                ||entry.codigo.Length==0 ||entry.testes.Length==0 ||string.IsNullOrWhiteSpace(entry.limites)
                ||!mappings.TryAdd(entry.id!,entry))
                throw new InvalidDataException("Mapa tecnico incompleto ou ID repetido.");
            foreach(var source in entry.codigo)
                if((!source.StartsWith("tools/",StringComparison.Ordinal)
                    &&!source.StartsWith("src/",StringComparison.Ordinal))
                    ||source.Contains("..",StringComparison.Ordinal)
                    ||source.Contains('\\')
                    ||!(source.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)
                        ||(source.StartsWith("tools/",StringComparison.Ordinal)
                           &&(source.EndsWith(".ps1",StringComparison.OrdinalIgnoreCase)
                              ||source.EndsWith(".psm1",StringComparison.OrdinalIgnoreCase))))
                    ||!Exists(source))
                    throw new InvalidDataException("Fonte mapeada invalida ou ausente: "+source);
            foreach(var test in entry.testes)
                if(!test.StartsWith("tests/",StringComparison.Ordinal)
                    ||test.Contains("..",StringComparison.Ordinal)
                    ||test.Contains('\\')
                    ||!test.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)
                    ||!Exists(test))
                    throw new InvalidDataException("Teste mapeado invalido ou ausente: "+test);
        }
        return mappings;
    }

    public static string Serialize(AuditReport report) =>
        JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true,NewLine="\n",
            Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})+"\n";
    public static void Generate(string repoRoot,string output,bool check=false)
    {
        var expected=Serialize(Analyze(repoRoot));
        if(check)
        {
            if(!File.Exists(output)
                || File.ReadAllText(output,Encoding.UTF8)!=expected)
                throw new InvalidOperationException("Auditoria mestre ausente ou desatualizada.");
        }
        else ImprovementRegistry.WriteAtomically(output,expected);
    }
}
