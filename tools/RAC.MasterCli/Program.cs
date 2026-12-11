using System.Text.Json;
using RAC.MasterCli;

try {
    if(args.Length==0) throw new ArgumentException("Comandos: registrar | triar.");
    var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    for(int i=1;i<args.Length;i++) {
        if(!args[i].StartsWith("--",StringComparison.Ordinal))
            throw new ArgumentException("Opcao invalida: "+args[i]);
        if(i+1<args.Length&&!args[i+1].StartsWith("--",StringComparison.Ordinal))
            values[args[i++]]=args[i];
        else values[args[i]]="true";
    }
    string FindRoot(string start) {
        for(var dir=new DirectoryInfo(start);dir is not null;dir=dir.Parent)
            if(File.Exists(Path.Combine(dir.FullName,"RAC.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Diretorio RAC.slnx nao encontrado.");
    }
    string root=FindRoot(AppContext.BaseDirectory);
    string Get(string key,string fallback="") => values.TryGetValue("--"+key,out var v)?v:fallback;
    string Required(string key) => values.TryGetValue("--"+key,out var v)&&v!="true"
        ?v:throw new ArgumentException("Campo obrigatorio: --"+key);
    string docs=Path.Combine(root,"docs");
    switch(args[0].ToLowerInvariant()) {
        case "registrar":
            var item=ImprovementRegistry.Register(Get("arquivo",Path.Combine(docs,"RAC-MELHORIAS-REGISTRO.json")),
                Required("tipo"),Required("titulo"),Required("descricao"),Required("origem"),
                Get("requisito"),Get("responsavel"),values.ContainsKey("--dry-run"));
            Console.WriteLine(JsonSerializer.Serialize(item,ImprovementRegistry.JsonOptions));
            break;
        case "triar":
            ImprovementTriage.Generate(
                Get("registro",Path.Combine(docs,"RAC-MELHORIAS-REGISTRO.json")),
                Get("inventario",Path.Combine(docs,"RAC-MASTER-INVENTARIO.md")),
                Get("saida",Path.Combine(docs,"RAC-MELHORIAS-TRIAGEM.json")),
                values.ContainsKey("--check"));
            Console.WriteLine("Triagem 44.02 validada; revisao humana obrigatoria.");
            break;
        case "auditar":
            var auditPath=Get("saida",Path.Combine(docs,"RAC-MASTER-AUDITORIA.json"));
            MasterAudit.Generate(root,auditPath,values.ContainsKey("--check"));
            var audit=MasterAudit.Analyze(root);
            Console.WriteLine($"Auditoria mestre: {audit.resumo.total} itens; {audit.resumo.checklistMarcado} marcados; {audit.resumo.revisaoPendente} aguardam revisao independente.");
            break;
        case "lacunas":
            var gapPath=Get("saida",Path.Combine(docs,"RAC-MASTER-LACUNAS.json"));
            MasterGapBacklog.Generate(root,gapPath,values.ContainsKey("--check"));
            var backlog=MasterGapBacklog.Analyze(root);
            Console.WriteLine($"Backlog 43.06: {backlog.total} itens; {backlog.comMapeamentoTecnico} com mapeamento tecnico; revisao humana obrigatoria.");
            break;
        case "revisar":
            var reviewPath=Get("saida",Path.Combine(docs,"RAC-MASTER-REVISAO-PRIORIDADES.json"));
            MasterPriorityReview.Generate(root,reviewPath,values.ContainsKey("--check"));
            var review=MasterPriorityReview.Analyze(root);
            Console.WriteLine($"Revisao 43.05: {review.total} requisitos; {review.semBeneficioComprovado} sem beneficio comprovado; aprovacao humana obrigatoria.");
            break;
        case "maturidade":
            var maturityPath=Get("saida",Path.Combine(docs,"RAC-MASTER-MATURIDADE.json"));
            MasterMaturityAssessment.Generate(root,maturityPath,values.ContainsKey("--check"));
            var maturity=MasterMaturityAssessment.Analyze(root);
            Console.WriteLine($"Maturidade 43.01: {maturity.niveis.Length} niveis definidos; {maturity.nivelHomologado} homologados por este avaliador; {maturity.totalRequisitos} requisitos sob revisao.");
            break;
        case "catalogo":
            var catalogPath=Get("saida",Path.Combine(docs,"RAC-MASTER-CATALOGO.json"));
            MasterCapabilityCatalog.Generate(root,catalogPath,values.ContainsKey("--check"));
            var catalog=MasterCapabilityCatalog.Analyze(root);
            Console.WriteLine($"Catalogo 43.02: {catalog.total} referencias; {catalog.estrategias} estrategias; {catalog.modelos} modelos; {catalog.ferramentas} ferramentas; {catalog.homologados} homologados por esta ferramenta.");
            break;
        case "scorecard":
            var scorePath=Get("saida",Path.Combine(docs,"RAC-MASTER-SCORECARD.json"));
            MasterValueScorecard.Generate(root,scorePath,values.ContainsKey("--check"));
            var score=MasterValueScorecard.Analyze(root);
            Console.WriteLine($"Scorecard 43.03: {score.indicadores.Length} indicadores; {score.requisitos} requisitos; {score.requisitosHomologados} homologados por este avaliador; operacoes financeiras nao autorizadas.");
            break;
        case "validar":
            var (ids,evidences)=MasterEvidenceValidator.Validate(Get("docs",docs));
            Console.WriteLine($"IDs unicos: {ids}; evidencias: {evidences}");
            break;
        default: throw new ArgumentException("Comando desconhecido: "+args[0]);
    }
}
catch(Exception e) {
    Console.Error.WriteLine(e.Message);
    Environment.ExitCode=1;
}
