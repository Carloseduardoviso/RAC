using System.Text.Json;
using RAC.MasterCli;

try {
    if(args.Length==0) throw new ArgumentException("Comandos: registrar | triar | avaliar | priorizar | radar | desempenho | experimentos | revisao-periodica | verificar-revisao-periodica | auditar | lacunas | revisar | maturidade | catalogo | scorecard | inventario-dependencias | inventario-dependencias-declaradas | grafo-dependencias-cache | inventario-pacotes-cache | recibo-escopo-git | recibo-artefatos-gerenciados | inventario-migrations | comparar-migrations | grafo-projetos | impacto-grafo-projetos | mapa-dependencias-capacidades | mapa-projetos-requisitos | comparar-grafo-projetos | consultar-indice-projetos | reconstruir-indice-projetos | validar.");
    // Strict dedicated grammar: do not let the generic CLI options parser
    // accept duplicate, reordered or arbitrary selectors for pinned metadata.
    if(args[0] is "consultar-indice-projetos" or "reconstruir-indice-projetos")
    {
        var (rebuildIndex,indexCommit)=MasterProjectIndex.ParseArguments(args);
        var indexRoot=FindRoot(AppContext.BaseDirectory);
        var index=rebuildIndex?MasterProjectIndex.Rebuild(indexRoot,indexCommit):MasterProjectIndex.Read(indexRoot,indexCommit);
        Console.WriteLine(JsonSerializer.Serialize(index,ImprovementRegistry.JsonOptions));
        if(!index.GitSourceVerified)Environment.ExitCode=2;
        return;
    }
    if(args[0]=="comparar-grafo-projetos")
    {
        var (baseCommit,targetCommit)=MasterProjectGraphCompare.ParseArguments(args);
        var graphRoot=FindRoot(AppContext.BaseDirectory);
        var comparison=MasterProjectGraphCompare.Query(graphRoot,baseCommit,targetCommit);
        Console.WriteLine(JsonSerializer.Serialize(comparison,ImprovementRegistry.JsonOptions));
        if(!comparison.ComparisonComplete)Environment.ExitCode=2;
        return;
    }
    if(args[0]=="recibo-artefatos-gerenciados")
    {
        var receipt=MasterManagedArtifactReceipt.Command(args);
        Console.WriteLine(JsonSerializer.Serialize(receipt,ImprovementRegistry.JsonOptions));
        return;
    }
    if(args[0]=="recibo-escopo-git")
    {
        var scopeRoot=FindRoot(AppContext.BaseDirectory);
        var receipt=MasterChangeScopeReceipt.Command(scopeRoot,args);
        Console.WriteLine(JsonSerializer.Serialize(receipt,ImprovementRegistry.JsonOptions));
        if(!receipt.ScopeMatches)Environment.ExitCode=2;
        return;
    }

    if(args[0]=="inventario-pacotes-cache")
    {
        var cacheRoot=FindRoot(AppContext.BaseDirectory);
        var manifest=MasterCachePackageIntegrity.Command(cacheRoot,args);
        Console.WriteLine(JsonSerializer.Serialize(manifest,ImprovementRegistry.JsonOptions));
        if(!manifest.ArchiveComparisonComplete)Environment.ExitCode=2;
        return;
    }

    if(args[0]=="grafo-dependencias-cache")
    {
        var cacheRoot=FindRoot(AppContext.BaseDirectory);
        var graph=MasterResolvedCacheGraph.Command(cacheRoot,args);
        Console.WriteLine(JsonSerializer.Serialize(graph,ImprovementRegistry.JsonOptions));
        if(!graph.CacheGraphObserved)Environment.ExitCode=2;
        return;
    }
    if(args[0]=="inventario-dependencias-declaradas")
    {
        var declaredRoot=FindRoot(AppContext.BaseDirectory);
        var declared=MasterDeclaredDependencyInventory.Command(declaredRoot,args);
        Console.WriteLine(JsonSerializer.Serialize(declared,ImprovementRegistry.JsonOptions));
        if(!declared.DeclaredInventoryComplete)Environment.ExitCode=2;
        return;
    }
    if(args[0]=="comparar-migrations")
    {
        var (baseCommit,targetCommit)=MasterMigrationCompare.ParseArguments(args);
        var manifestRoot=FindRoot(AppContext.BaseDirectory);
        var comparison=MasterMigrationCompare.Query(manifestRoot,baseCommit,targetCommit);
        Console.WriteLine(JsonSerializer.Serialize(comparison,ImprovementRegistry.JsonOptions));
        if(!comparison.ComparisonComplete)Environment.ExitCode=2;
        return;
    }
    if(args[0]=="inventario-migrations")
    {
        var commit=MasterMigrationManifest.ParseArguments(args);
        var manifestRoot=FindRoot(AppContext.BaseDirectory);
        var manifest=MasterMigrationManifest.Query(manifestRoot,commit);
        Console.WriteLine(JsonSerializer.Serialize(manifest,ImprovementRegistry.JsonOptions));
        if(!manifest.ManifestComplete)Environment.ExitCode=2;
        return;
    }
    if(args[0]=="mapa-projetos-requisitos")
    {
        var graphRoot=FindRoot(AppContext.BaseDirectory);
        var map=MasterRequirementProjectMap.Command(graphRoot,args);
        Console.WriteLine(JsonSerializer.Serialize(map,ImprovementRegistry.JsonOptions));
        if(!map.AnalysisComplete)Environment.ExitCode=2;
        return;
    }
    if(args[0]=="mapa-dependencias-capacidades")
    {
        var graphRoot=FindRoot(AppContext.BaseDirectory);
        var map=MasterCapabilityDependencyMap.Command(graphRoot,args);
        Console.WriteLine(JsonSerializer.Serialize(map,ImprovementRegistry.JsonOptions));
        if(!map.MappingComplete)Environment.ExitCode=2;
        return;
    }
    if(args[0]=="impacto-grafo-projetos")
    {
        var graphRoot=FindRoot(AppContext.BaseDirectory);
        var impact=MasterProjectGraphImpact.Command(graphRoot,args);
        Console.WriteLine(JsonSerializer.Serialize(impact,ImprovementRegistry.JsonOptions));
        if(!impact.AnalysisComplete)Environment.ExitCode=2;
        return;
    }
    if(args[0]=="grafo-projetos")
    {
        var graphRoot=FindRoot(AppContext.BaseDirectory);
        var graph=MasterProjectGraph.Command(graphRoot,args);
        Console.WriteLine(JsonSerializer.Serialize(graph,ImprovementRegistry.JsonOptions));
        if(!graph.ProjectDiscoveryComplete||!graph.LiteralGraphCompliant)Environment.ExitCode=2;
        return;
    }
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
        case "avaliar":
            ImprovementAssessment.Generate(
                Get("registro",Path.Combine(docs,"RAC-MELHORIAS-REGISTRO.json")),
                Get("evidencias",Path.Combine(docs,"RAC-MELHORIAS-EVIDENCIAS-AVALIACAO.json")),
                Get("saida",Path.Combine(docs,"RAC-MELHORIAS-AVALIACAO.json")),
                values.ContainsKey("--check"));
            Console.WriteLine("Avaliacao 44.03 validada; pareceres declarados, revisao humana obrigatoria.");
            break;
        case "priorizar":
            ImprovementPrioritization.Generate(
                Get("registro",Path.Combine(docs,"RAC-MELHORIAS-REGISTRO.json")),
                Get("evidencias",Path.Combine(docs,"RAC-MELHORIAS-EVIDENCIAS-AVALIACAO.json")),
                Get("planejamento",Path.Combine(docs,"RAC-MELHORIAS-PLANEJAMENTO.json")),
                Get("inventario",Path.Combine(docs,"RAC-MASTER-INVENTARIO.md")),
                Get("saida",Path.Combine(docs,"RAC-MELHORIAS-PRIORIZACAO.json")),
                values.ContainsKey("--check"));
            Console.WriteLine("Priorizacao 44.04 validada; ordem consultiva e revisao humana obrigatoria.");
            break;
        case "radar":
            ImprovementTechnologyRadar.Generate(root,
                Get("observacoes",Path.Combine(docs,"RAC-MELHORIAS-RADAR-OBSERVACOES.json")),
                Get("inventario",Path.Combine(docs,"RAC-MASTER-INVENTARIO.md")),
                Get("saida",Path.Combine(docs,"RAC-MELHORIAS-RADAR.json")),
                values.ContainsKey("--check"));
            Console.WriteLine("Radar 44.05 validado; observacoes consultivas e revisao humana obrigatoria.");
            break;
        case "desempenho":
            ImprovementPerformanceReview.Generate(root,
                Get("registro",Path.Combine(docs,"RAC-MELHORIAS-REGISTRO.json")),
                Get("observacoes",Path.Combine(docs,"RAC-MELHORIAS-REVISAO-OBSERVACOES.json")),
                Get("saida",Path.Combine(docs,"RAC-MELHORIAS-REVISAO-DESEMPENHO.json")),
                values.ContainsKey("--check"));
            Console.WriteLine("Revisao 44.06 validada; evidencias declaradas e revisao humana obrigatoria.");
            break;
        case "experimentos":
            ImprovementExperiments.Generate(
                Get("registro",Path.Combine(docs,"RAC-MELHORIAS-REGISTRO.json")),
                Get("inventario",Path.Combine(docs,"RAC-MASTER-INVENTARIO.md")),
                Get("planos",Path.Combine(docs,"RAC-MELHORIAS-EXPERIMENTOS-PLANOS.json")),
                Get("saida",Path.Combine(docs,"RAC-MELHORIAS-EXPERIMENTOS.json")),
                values.ContainsKey("--check"));
            Console.WriteLine("Experimentos 44.07 validados; nenhuma execucao, homologacao ou ativacao autorizada.");
            break;
        case "revisao-periodica":
            DateOnly ParseReviewDate(string value) => DateOnly.ParseExact(value, "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture);
            var asOf = ParseReviewDate(Required("data"));
            if (values.ContainsKey("--ultima-revisao") && values.ContainsKey("--historico"))
                throw new ArgumentException("Use --ultima-revisao ou --historico, nao ambos.");
            DateOnly? lastReview = values.ContainsKey("--ultima-revisao")
                ? ParseReviewDate(Required("ultima-revisao"))
                : ImprovementPeriodicReviewHistory.ReadLatest(
                    Get("historico",Path.Combine(docs,"RAC-MELHORIAS-REVISAO-PERIODICA-HISTORICO.json")),asOf);
            var performance = ImprovementPerformanceReview.Analyze(root,
                Get("registro",Path.Combine(docs,"RAC-MELHORIAS-REGISTRO.json")),
                Get("observacoes",Path.Combine(docs,"RAC-MELHORIAS-REVISAO-OBSERVACOES.json")));
            Console.WriteLine(JsonSerializer.Serialize(
                ImprovementPeriodicReview.Analyze(performance,asOf,lastReview),ImprovementRegistry.JsonOptions));
            break;
        case "verificar-revisao-periodica":
            var evidenceDate = DateOnly.ParseExact(Required("data"), "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture);
            var history = ImprovementPeriodicReviewHistory.ReadValidated(
                Get("historico",Path.Combine(docs,"RAC-MELHORIAS-REVISAO-PERIODICA-HISTORICO.json")),evidenceDate);
            var evidence = ImprovementPeriodicReviewEvidence.Verify(history, evidenceDate,
                Required("id"), Required("arquivo"));
            Console.WriteLine(JsonSerializer.Serialize(evidence, ImprovementRegistry.JsonOptions));
            if (!evidence.hashCorresponde) Environment.ExitCode = 2;
            break;
        case "auditar":
            var auditPath=Get("saida",Path.Combine(docs,"RAC-MASTER-AUDITORIA.json"));
            MasterAudit.Generate(root,auditPath,values.ContainsKey("--check"));
            var audit=MasterAudit.Analyze(root);
            Console.WriteLine($"Auditoria mestre: {audit.resumo.total} itens; {audit.resumo.checklistMarcado} marcados; {audit.resumo.revisaoPendente} aguardam revisao independente.");
            break;
        case "progresso":
            var progressPath=Get("saida",Path.Combine(docs,"RAC-MASTER-PROGRESSO.json"));
            MasterRequirementProgress.Generate(root,progressPath,values.ContainsKey("--check"));
            var progress=MasterRequirementProgress.Analyze(root);
            Console.WriteLine($"Progresso documental: {progress.totalRequisitos} requisitos; {progress.checklistMarcado} marcados; {progress.codigoETestesMapeados} com codigo e testes mapeados; {progress.homologados} homologados; percentual global indisponivel.");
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
        case "gerar-master":
            MasterDocumentGenerator.Generate(root, values.ContainsKey("--check"), values.ContainsKey("--write"));
            Console.WriteLine("Gerador C# 44.08: inventario e historico equivalentes ou atualizados, sem alterar homologacao.");
            break;
        case "inventario-dependencias":
            var inventory=MasterDependencyInventory.Inspect(root);
            Console.WriteLine(JsonSerializer.Serialize(inventory, ImprovementRegistry.JsonOptions));
            if(!inventory.metadadosLocaisDisponiveis) Environment.ExitCode=2;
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
