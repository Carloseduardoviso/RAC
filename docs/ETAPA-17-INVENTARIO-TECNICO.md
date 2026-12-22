# Etapa 17 - Inventario tecnico e incremento de capacidade operacional

Data: 2026-12-22. Base inspecionada na worktree isolada: ba5103f. Fonte: ETAPA-17-INTELIGENCIA-OPERACIONAL.md e mapa de convergencia RAC-MASTER-PLAN.md. Os 30 requisitos abaixo sao a unidade deste inventario; referencias a codigo existente indicam reaproveitamento, NAO homologacao. Nao alterar checkboxes originais por evidencia parcial.

| ID | Evidencia/estado tecnico observado | Lacuna para aceite |
|---|---|---|
| 17.01 | Parcial: RacMarketDataService, DanielDiscoveryWorker, DanielDiscoveryStore, RebecaOfficialNewsWorker. | Cobertura e qualidade continuas por mercado, horario e trilha integrada ao Brain. |
| 17.02 | Parcial: FederalReserveNewsClient usa feed publico fixo, FinancialRssParser e RebecaOfficialNewsWorker. | Ampliar fontes autorizadas BCB/commodities/cambio/calendarios; revisoes e evidencia temporal. |
| 17.03 | Nao demonstrado: nao localizada coleta dedicada CVM/B3 no inventario de clientes. | Adaptadores/eventos corporativos licenciados e verificacao point-in-time. |
| 17.04 | Nao demonstrado: clientes Binance sao de mercado, nao evidencia on-chain. | Fontes blockchain autorizadas, cobertura e deteccao sem inferir identidade. |
| 17.05 | Parcial: ResearchExperimentCatalog, ResearchExperimentPlan, ResearchExperimentReplay, RacResearchPromotionGate, IndependentResearchGate. | Orquestracao ponta a ponta e homologacao independente PAPER, sem duplicar catalogo. |
| 17.06 | Parcial: ResearchHypothesisBacklog, ResearchStrategyCandidates, ResearchExperimentIdentity. | Geracao supervisionada versionada, sandbox e comprovacao de revisao humana. |
| 17.07 | Parcial: RacShadowSixMonthValidation, RacShadowOverfitDiagnostics, PaperStrategyWalkForward, IndependentResearchGate. | Competicao sustentada com benchmark independente e amostras suficientes; nao forcar aprovacao. |
| 17.08 | Parcial: IndependentResearchDeterioration.Evaluate detecta drawdown, dados invalidos e meses negativos. | Drift mais amplo, alertas sustentados e integracao revisao/suspensao autorizada, sem alterar estrategia. |
| 17.09 | Parcial: RafaelCapitalDistribution, RafaelCapitalAnalysis, RafaelAllocationCapacity. | Perfis por carteira, metas e segregacao; dependencias da etapa 11. |
| 17.10 | Parcial: RacSpotPortfolioService e telas existentes. | Contrato Web por carteira/instituicao, autorizacao e dupla alocacao, apos etapa 10/11. |
| 17.11 | Parcial: PaperLedgerAssessment, MiguelMovementReconciliation, MiguelPositionReconciliation. | Atribuicao reconciliada por carteira, fator, versao de estrategia e periodo; ledger oficial permanece intacto. |
| 17.12 | Parcial: PaperLedgerAssessment liquida PnL/custos fechados; PaperPerformanceMath e SpotValuationCalculator. | Decomposicao completa, proventos/cambio/impostos e incerteza sem causalidade indevida. |
| 17.13 | Parcial: GabrielPerformanceAnalysis, GabrielStrategyRanking, PaperPerformanceMath. | Benchmark por classe/moeda/horizonte com metodologia versionada, risco e custo liquidos. |
| 17.14 | Parcial: PaperStrategyShadowComparison.Run executa duas alternativas em janelas disjuntas, capital e custos hipoteticos; nenhuma ordem. | Competicao operacional paralela com mesmos dados e capital virtual segregado; validar dependencias. |
| 17.15 | Parcial: PaperExecutionAudit modela taxas/impacto/gaps e PaperLiquidityStressAudit. | Latencia, preenchimentos parciais, profundidade, estimativas de slippage e promocao independente. |
| 17.16 | Parcial: SamuelBookDepth, SamuelLiquidityAnalysis, SamuelLiquidityCapacity. | SOR multicorretora (etapa 10), custo por quantidade, probabilidade/latencia sem ordens. |
| 17.17 | Parcial: LucasExchangeHealthAnalysis, LucasConnectivityService e MiguelAuditReport. | Historico comparable por mercado/conta, rejeicoes e qualidade de execucao; depende de adaptadores. |
| 17.18 | Parcial: PaperExitCapacityGate, PaperExecutionAudit e MiguelIntegrityAudit. | SOR com reconciliacao de ambiguidade e idempotencia multi-conta; nao operar sem alternativa. |
| 17.19 | Parcial: RacSafetyDiagnostics, RacSafetyMonitoringService, RacAgentHeartbeatMonitor e MiguelIntegrityAudit. | Integracao Guardian/War Room/Brain e anomalias de dados/memoria/recursos; nao criar outro motor de risco. |
| 17.20 | Parcial: RacOrganizationDrainPolicy, PaperStopRecovery, PaperRecoveryApproval, PaperRecoveryRehearsal. | Isolamento proporcional e recuperacao operacional monitorada, revisao/reativacao humana. |
| 17.21 | Parcial: RacCollectiveMemoryHistoryReader, RacCollectiveMemoryProvenanceReader, ResearchExecutionManifestStore, ResearchAbstentionCustodyJournal. | Event log e snapshots versionados transversais, retenção, controle de acesso e integridade. |
| 17.22 | Parcial: RacCollectiveMemoryHistoryReader, RacFrozenDecisionAudit e ResearchExecutionManifestStore. | Reconstrucao coerente multi-dominio por data e versoes, com lacunas explicitadas. |
| 17.23 | Parcial: RacCollectiveEvidenceReplayInspection verifica reproducao de evidencia, ResearchExperimentReplay, PaperRecoveryRehearsal. | Replay incidente/decisao transversal, relogio simulado deterministico e testes sem efeitos externos. |
| 17.24 | Incremento parcial: RacOperationalResourcePolicy recebe amostra CPU/RAM/storage/GPU/VRAM/filas e agentes com timestamp e fonte declarada; nao confunde indisponivel com zero. | Coletor autenticado por host/conta, series temporais e observabilidade real. |
| 17.25 | Nao demonstrado: nao localizada otimizacao de inferencia local integrada ao monitoramento de recursos. | Benchmark de cache/batching/concorrencia/latencia/energia/qualidade sem instalacao ou custo externo. |
| 17.26 | Incremento parcial: envelope fisico reduz apenas propostas da RacOrganizationCapacityPolicy; defere somente trabalho nao critico como recomendacao, preserva risco/recuperacao. | Aplicacao operacional autorizada, identificacao de criticidade, scheduler seguro, evidencia de consumo e recomendacao de hardware. |
| 17.27 | Parcial: RAC.Web contem telas e trading-floor-responsive.css; manifesto/service worker PWA nao localizado. | Instalacao PWA, responsividade real, cache sem segredos e testes mobile. |
| 17.28 | Parcial: RacAuthentication, RacAgentAuthentication, ProductionRiskPolicyEndpoints, risk-security.js. | Alertas mobile, reautenticacao/controle de acao critica e auditoria ponta a ponta, sem reativacao. |
| 17.29 | Pendente: cenarios integrados PAPER dependem das entregas anteriores e evidencia independente. | Homologacao real dos criterios listados, inclusive custo externo zero. |
| 17.30 | Pendente: autorizacao operacional nao concedida. | Aceite humano especifico, monitoramento, reversao e ativacao gradual por modulo. |

## Incremento isolado 17.24/17.26 - envelope de pressao operacional

- P2; dependencias: politica de capacidade 08.16.21 existente (reutilizada sem alteracao), medicao real e inferencia etapa 13 pendentes; nao depende de modificar ledger, banco, API ou risco.
- RacOperationalResourcePolicy.Evaluate valida percentuais usados [0,100], limites (0,100], idade maxima configurada <= 1 dia, fila e contagens nao negativas, identidade de fonte sem espacos extremos/controles. Fonte e limites sao declaracoes do chamador, nao telemetria autenticada nem politica de seguranca oficial. Snapshot posterior ao relogio informado, expirado, agente inconsistente com o envelope de capacidade ou metrica obrigatoria ausente: EVIDENCE_INCOMPLETE. Pressao inclusiva no limite: PRESSURE. Caso contrario HEADROOM. GPU/VRAM devem compor par; CPU-only explicitamente configurado pode omitir ambos, sem fingir medir GPU.
- Reutiliza RacOrganizationCapacityPolicy para custo, teto, demanda sustentada e cooldown. A pressao nao concede novas vagas; preserva aprovacao do dono se houver pedido de aumento de orcamento. Resultado consultivo: DeferNonCriticalWork e PreserveCriticalWork, sem suspensao real, contratacao, ativacao, permissao ou ordem.
- Criterios parciais de aceite: fixtures deterministicas para limiar de seis dimensoes, ausencia/expiracao/futuro, consistencia das contagens, modo CPU-only, orcamento/cooldown/demanda e valores impossiveis; regressao dos testes de capacidade ja existentes. Sem medições inventadas, nenhuma mudanca operacional e sem homologacao global.
- Fora do incremento: coleta real, persistencia/proveniencia autenticada, tela, aplicacao de prioridades e otimizacao de inferencia. Nenhuma alteracao de Program/DbContext/migrations/cronograma gerado. Integracao/Git principal dependem da revisao da coordenacao.

## Evidencias da verificacao local - 2026-12-22

- Restauracao exclusivamente de cache NuGet local: exit 0, sem instalar infraestrutura/servicos. Baseline Release: 9/9 testes de capacidade, exit 0 (stage17-resource-baseline-20261222.log).
- RED inicial: CS0246 (classe do contrato ausente), exit 1 (stage17-resource-red-20261222.log). GREEN inicial: 30/30, 21 novos e 9 de regressao, exit 0 (stage17-resource-green-20261222.log).
- RED comportamental: 22/23, 1 falha comprovada (COOLDOWN esperado vs RESOURCE_PRESSURE), exit 1. Correcao preserva motivos preexistentes de cooldown, demanda e orcamento sem mascarar pressao. GREEN final: 32/32, 23 novos e 9 de regressao, 0 falhas, 0 ignorados, exit 0; tempo de testes 4,80s. Logs stage17-resource-denial-red-20261222.log e stage17-resource-denial-green-20261222.log.
- Build dos projetos dependentes no comando de testes Release aprovado. Suite integral nao iniciada nesta frente por coordenacao de CPU e concorrencia com as etapas 08/10/14; validar na integracao antes de afirmar regressao global. Nenhum ambiente operacional acessado.
- Checklist original permanece pendente: incremento de politica de observacao/planejamento somente, sem monitor real ou executor de prioridades.
