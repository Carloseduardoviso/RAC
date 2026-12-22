# Etapa 11 - Inventario tecnico multiativos e carteiras

Data 2026-12-22. Base isolada b8df3ba. Fonte ETAPA-11-MULTIATIVOS.md: 18 entregas originais (11.01–18), 15 da selecao inteligente (19–33), 15 da extensao de instituicoes/carteiras (34–48), total 48 IDs; criterios de aceite textuais nao sao IDs extras. Nenhum checklist marcado por inventario ou codigo isolado. Preservar 08.16/09/10 e integracao Binance existente.

| ID | Evidencia/candidato a reutilizacao | Lacuna |
|---|---|---|
| 11.01 | RacMarketSymbols/MarketData so pares Binance USDT; novo catalogo declarativo de instrumentos versionados. | Persistencia/migracao incremental, calendarios e liquidacao oficiais, integracao/adaptadores. |
| 11.02 | BinancePublicMarketClient e BrokerPublicMarketRegistry publicos PAPER. | B3/licenca/termos/custos/API verificados; nenhuma integracao presumida. |
| 11.03 | BrokerAccountScope/Profile, BrokerAccountDirectoryPolicy, BrokerAccountMetadataStore, BrokerCredentialVault (10). | Cadastro Web e adaptadores B3 homologados, credenciais por dono; nao presumir negociacao. |
| 11.04 | RacOrganizationDepartmentStore e estrutura de agentes dinamica. | Departamento acoes e fundamentos especificos, fontes e estrategias homologadas. |
| 11.05 | Idem; SamuelLiquidityAnalysis apenas evidencia de liquidez em escopo existente. | Departamento FIIs, indicadores e sustentabilidade verificados. |
| 11.06 | RacOrganizationDemandReader, RacOrganizationProvisioningStore, RacOrganizationLeadershipProposalArchive, treino/politicas 08.16. | Integrar demandas por classe/mercado e supervisao, capacidade e veto independente. |
| 11.07 | ResearchSourceStore/ReviewStore, ResearchLicenseStore, RacCollectiveMemoryProvenanceReader. | Demonstracoes/indicadores fundamentais point-in-time licitados, revisao e cobertura. |
| 11.08 | RacStrategyEvaluator, ResearchMarketRegime, SamuelLiquidityAnalysis. | Estrategias por classe, sessoes/leiloes/feriados/interrupcoes B3; catalogo nao infere calendario. |
| 11.09 | SpotPortfolio e SpotCashFlowNote historicos, PaperLedgerAssessment para PAPER. | Eventos/proventos/dividendos/JCP/FII por conta e direito, conciliacao e nao garantia. |
| 11.10 | SpotInvestmentPlan e PaperProfitRealizationPolicy em escopo anterior. | Opt-in real por carteira, saldo liquidado e limites autenticos; sem ativacao. |
| 11.11 | SpotPortfolioSnapshot, SpotValuationCalculator, PaperLedgerAssessment, RacTreasuryPlanning, RacFxCashExposurePlanning. | Razao multiclasse por conta/carteira, posicoes/custos/proventos/PnL reconciliado sem dupla contagem. |
| 11.12 | RafaelAllocationCapacity, RafaelCapitalDistribution, ProductionRiskPolicyStore. | Configuracao Web/limites por classe, tributos/custos e rebalanceamento autorizado. |
| 11.13 | MiguelMovementReconciliation / PaperLedgerAssessment. | Eventos corporativos, custo medio, regras tributarias versionadas e revisao profissional. |
| 11.14 | ProductionRiskGate, PaperRisk, PaperRiskDiagnostics, PaperStopRecovery. | Risco global/conta/classe, concentracao/correlacao/liquidez, parada segura sem alavancagem. |
| 11.15 | index.html/app.js, risk-security e agent-admin Web existentes. | Dashboard completo multiativos/contas, ambientes segregados, rentabilidade liquida. |
| 11.16 | ResearchExperimentReplay, IndependentResearchGate, PaperStrategyWalkForward, RacShadowSixMonthValidation. | B3 e FIIs, eventos/impostos/point-in-time, custos e controle de vieses/prospectivo. |
| 11.17 | BrokerPublicMarketRegistry e metadata/vault, testes existentes PAPER/isolados. | Homologacao de adaptadores B3/contas e execucao/cancelamento/reconciliacao/falhas/seguranca. |
| 11.18 | Pendente: gate de ativacao anterior nao autoriza novas classes/contas. | Homologacao independente, aprovacao humana e rollback. |
| 11.19 | Novo catalogo representa tambem ETF/BDR/FIAGRO/FI-INFRA como metadados, nao elegiveis. | Homologacao individual, adaptadores, regras, fonte licenciada; sem renda fixa/internacional direto neste escopo. |
| 11.20 | DanielMarketDiscovery e RebecaMarketEvidenceReader. | Universo B3 licenciado, elegibilidade, validade/monitoramento. |
| 11.21 | DanielCandidateRanking e GabrielStrategyRanking. | Ranking fundamentalista multi-classe por objetivo, liquidez/risco/confianca. |
| 11.22 | Nao localizado modelo especifico de preco justo para acoes/FIIs. | Metodologias por classe, intervalos/sensibilidade e premissas verificaveis. |
| 11.23 | IndependentResearchDeterioration (estrategias). | Deterioracao de fundamentos/governanca/credito e tese, sem venda por queda isolada. |
| 11.24 | PaperStrategyShadowComparison e RacShadowDashboardReport (pesquisa). | Alternativas por posicao, manter/caixa, retorno liquido incerto e risco comparavel. |
| 11.25 | RafaelAuditedResearchAllocation, RafaelAllocationCapacity. | Substituicao somente apos vantagem e gate de risco, custo/liquidacao/reconciliacao. |
| 11.26 | PaperExecutionAudit, SamuelLiquidityCapacity e PaperProfitabilityDiagnostics. | Tributos vigentes verificados, custos reais/estimados e revisao. |
| 11.27 | RafaelCapitalDistribution e ProductionRiskPolicyStore. | Rebalanceamento por carteira, tolerancia/rotatividade e autorizacoes. |
| 11.28 | Nao localizado monitor de proventos corporativos dedicado. | Fatos anunciados vs estimativas, sustentabilidade e conciliacao. |
| 11.29 | DanielCandidateRanking (mercados). | Metodos de valuation por classe, armadilhas de valor e incerteza. |
| 11.30 | RacAnaAdvisory, RebecaMarketAdvisoryReport e ResearchLeadershipReview. | Gestao de teses por ativo/evento, evidencia/confiança e revisao periodica. |
| 11.31 | ana-advisories.html e scientific-review Web existentes. | Dashboard multiativos de oportunidades/decisoes/parâmetros/custos. |
| 11.32 | RacShadowOverfitDiagnostics, IndependentResearchFreeze e ResearchExecutionManifest. | Benchmarks/contrafactuais multiativos, versoes, vieses e aprendizado supervisionado. |
| 11.33 | Pendente: homologacao do motor depende de 11.19–32. | PAPER independente, custos/eventos/impostos/prospectivo/veto de risco. |
| 11.34 | BrokerAccountDirectoryPolicy/MetadataStore e BrokerCredentialVault. | Instituicoes tradicionais candidatas, adaptadores/termos/capacidades verificados. |
| 11.35 | SpotPortfolioSnapshot e SpotInvestmentPlan sao historico/planos por dono. | Registro persistente de carteiras logicas com CRUD/arquivo/historico. |
| 11.36 | BrokerAccountScope e tesouraria com PortfolioId declarado. | Vinculo persistente a conta/ambiente e segregacao contabil, reservas/dupla alocacao. |
| 11.37 | Catalogo multi-classe declarativo e BrokerProviderDeclaration. | Validar classes/ativos autorizados por carteira e adaptador com fonte homologada. |
| 11.38 | RacFinancialGoalPlanning, RafaelCapitalGrowth. | Objetivos e horizonte por carteira, autonomia configuravel e revisao. |
| 11.39 | ProductionRiskPolicyStore, RafaelAllocationCapacity e politica de tesouraria. | Limites por carteira e prevalencia global, reserva/setor/rotatividade. |
| 11.40 | SpotPortfolio, MiguelMovementReconciliation, PaperLedgerAssessment. | Sincronizar/conciliar por varias contas, cotacao vencida/ordens/proventos/liquidacao. |
| 11.41 | BrokerAccountProfile Disabled/PaperPublicReadEnabled. | Modos assistido/leitura/automatico autorizados por API, sem bypass. |
| 11.42 | SpotInvestmentPlan e RacFinancialGoalPlanning. | Opt-in por carteira e saldo liquidado, sem presumir aporte ou reinvestimento. |
| 11.43 | RafaelAuditedResearchAllocation, pesquisa de alternativas. | Controle individual de substituicao, vantagem minima/custos e aprovacoes. |
| 11.44 | RacTreasuryPlanning, RacFxCashExposurePlanning e SpotValuationCalculator (escopos consultivos). | Consolidacao multiclasse entre instituicoes/carteiras/ambientes sem dupla contagem. |
| 11.45 | RacTreasuryPlanning exige evidencia de extrato declarada. | Importacao de formatos autorizados e validação autentica de origem/idempotencia. |
| 11.46 | RacOrganizationHiringPolicy e Read/Provisioning/LeadershipProposal. | Demanda por carteira, competencias e orcamento sem permissao financeira. |
| 11.47 | agent-admin/risk-security Web existentes. | Dashboard administrativo persistente de contas/carteiras e parada individual/global. |
| 11.48 | Pendente. | Homologacao integrada de cadastro, segredo, permissoes/isolamento, importacao/execucao simulada/recuperacao. |

## Criterios de aceite (AC textuais da fonte)

- Configuracao Web sem editar codigo, multiplas carteiras independentes e comparacao/substituicao justificavel: pendentes em 11.03/15/31/34–47.
- Isolamento PAPER/TESTNET/REAL, risco global e por carteira e ausencia de operacao quando falta alternativa: reutilizar 08–10; nenhum dado de catalogo concede elegibilidade, adaptador ou permissao.
- Somente leitura/manual quando nao houver API de ordens, cofres, nunca expor segredos/logs/git, sem scraping login/MFA: BrokerAccountScope/DirectoryPolicy/Vault candidatos, homologacao pendente.
- Nao autorizar ordens, saque, transferencia, margem, alavancagem, venda descoberta, inscricao/compra ou contratacao paga. Homologar 11.17/33/48 antes de ativacao 11.18 com aprovacao separada. Catalogo declarativo e testes nao satisfazem esses gates.

## Incremento 11.01/11.19 - Contrato declarativo de instrumento e catalogo point-in-time

- RacInstrumentIdentity identifica mercado, ticker, classe, moeda de cotacao e base (cripto). BINANCE_SPOT admite pares cripto declarados cuja grafia combina base e moeda; B3 admite classes brasileiras declaradas em BRL. Acoes/FIIs/cripto sao escopo inicial; ETF/BDR/FIAGRO/FI-INFRA ficam como metadados da expansao 11.19, sem elegibilidade/ativacao. Nenhum ticker, lote, precisao, dia de liquidacao ou sessao oficial foi inferido; fixtures sao ficticias. Nao confundir mercado com corretora/conta: BrokerAccountScope (10) permanece identidade separada. RacMarketSymbols e adaptadores permanecem inalterados; LegacyCryptoReferenceCompatible apenas informa compatibilidade de ticker ja existente, nao amplia universo ou permissao.
- Revisao imutavel declarada com versao positiva, fonte e SHA256, observacao <= disponibilidade, vigencia [inicio,fim) e calendario/precisao/tick/lote/liquidacao informados. Metadados ausentes explicitamente nulos, MetadataComplete false; limites informados sao consistencia numerica do contrato, nao regra oficial de mercado. Tick/lote positivos e compatíveis com precisao declarada; liquidacao declarada em dias uteis, sem motor de calendario oficial.
- Build recebe AsOfUtc e limite de idade de evidencia, ate 365 dias. Evidencia indisponivel naquele instante nao aparece, nao contamina a reconciliacao e nao altera digest historico; vigencia futura nao e instrumento ativo. Rejeita fonte/identidade/tempo malformados conhecidos. Mesmo mercado/ticker com revisoes ativas sobrepostas ou versao conflitante fica sem selecao, sem escolher a que parece melhor. Metadados vencidos sao excluidos; excecao/ausencia nao vira valor zero. Duplicatas identicas canonicas sao idempotentes, digest SHA256 vincula revisoes conhecidas/canônicas e politica de frescor. Lookup somente por identidade exata, sem ticker-only/fallback. Digest e fonte declarados, nao assinatura, licenca verificada ou autenticacao.
- Todos os registros e snapshot mantem TradingAuthorized=false; OperationallyVerified=false em cada instrumento. Nenhuma carteira/ordem/risco ou persistencia criada; fontes oficiais e calendario efetivo, mapeamento por conta, migracao incremental e API/Web permanecem pendentes. Preservar restricoes de escopo 11.01/19, 11.17/33/48 e autorizacao humana separada.

## Evidencias de desenvolvimento e verificacao

- Guarda de CPU: builds adiados nas leituras 91/90, 100/96, 96/54 e 85/42, sem compilar por essas chamadas. RED liberado apos duas leituras consecutivas 34/44; restore de cache NuGet local exit 0, TDD com -m:2. CS0246 esperado (identidade/revisao/catalogo ausentes), exit 1 (stage11-instrument-red-guarded3-20261222.log).
- GREEN aguardou novamente CPU abaixo de 80% em duas leituras consecutivas; amostras que liberaram 68/45. Build e testes Release aprovados: 47/47, 8 novos +39 regressoes de BrokerPublicMarket, SpotPortfolioValuation, RacTreasuryPlanning e RacFxCashExposurePlanning; zero falhas/ignorados, exit 0, tempo de testes 7,83s. Log stage11-instrument-green-20261222.log.
- Fixtures comprovam isolamento por identidade, revisoes sem sobreposicao, exclusao de dados indisponiveis no passado sem alterar digest, ausencias/staleness explicitas, deduplicacao, rejeicao de fonte/tempo/precisao/quantidade invalidos e classes candidatas sem permissoes. Dados sinteticos, nenhum provedor B3/conta/ticker real consultado ou aprovado.
- Sem suite integral nesta frente por coordenacao de CPU, persistencia/adaptadores/AC integrados pendentes. Nenhum deploy, push, operacao, cobranca, segredo ou alteracao de risco. 11.01/11.19 permanecem parciais.
