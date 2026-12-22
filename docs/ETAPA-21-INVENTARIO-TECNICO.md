# Etapa 21 - Inventario tecnico de 30 entregas, base ec95c9f

Leitura de ETAPA-21-INTELIGENCIA-COMPETITIVA.md e mapa de convergencia do RAC-MASTER-PLAN.md. Prioridade inicial B (21.04-09), desenvolvimento em componentes isolados, sem alterar checklist mestre. A coluna situacao distingue evidencia de codigo da conclusao do requisito: nenhuma homologacao integral e alegada.

| ID | Evidencia tecnica na base e proximas lacunas |
|---|---|
| 21.01 | Parcial: GabrielQuantitativeResearch, ResearchStrategyCandidates, ResearchExperimentCatalog e DanielResearchSnapshot. Alpha Hunter unificado, dados alternativos autorizados e integracao com Factory nao comprovados. |
| 21.02 | Parcial: ResearchBacktestParameters, IndependentResearchGate e Replay aplicam custos/risco e janelas independentes. Impostos, benchmarks e dados point-in-time integrados nao comprovados. |
| 21.03 | Parcial: IndependentResearchDeterioration identifica meses negativos consecutivos e risco; alerta/revisao existentes. Alpha decay/drift estatistico generalizado pendente. |
| 21.04 | Parcial: experimentos, replay, gates, revisao e monitoramento ja existentes; incremento de protocolo de familia abaixo. Ciclo cientifico integral automatico pendente. |
| 21.05 | Parcial: freeze individual, RacScientificReviewChecklist, RacShadowOverfitDiagnostics e novo manifesto de familia. Registro persistente no Brain e controles completos contra vieses pendentes. |
| 21.06 | Parcial: ResearchExecutionManifest, ResearchEngineCatalog, IndependentResearchArchiveEvidence, ResearchExperimentReplay e walk-forward. Versoes, sementes, ambiente e reproducao integrada de todo escopo pendentes. |
| 21.07 | Parcial: PaperStrategyShadowComparison e simulacao PAPER existentes; torneio permanente com capital virtual isolado e regras uniformes nao comprovado. |
| 21.08 | Parcial: GabrielStrategyRanking, ResearchExperimentRankingCli e catalogo; campeonato com benchmarks e registro comparavel integral pendente. |
| 21.09 | Parcial: metricas de retorno, risco, trades e drawdown no gate/replay; ranking completo Sharpe/Sortino, consistencia e autorizacao aplicavel pendentes. |
| 21.10 | Parcial: RebecaNewsCalendar e planejamento de horarios; Market Clock multi-mercado, feriados e interrupcoes nao comprovado. |
| 21.11 | Pendente evidencia de catalogo oficial versionado por mercado e horario de verao. Calendario de noticias nao equivale a calendario de negociacao. |
| 21.12 | Parcial: RacSpecialistSchedulePlan e workers existentes; escalonamento por sessoes com servicos criticos sempre ativos pendente. |
| 21.13 | Pendente evidencia de Dividend Intelligence multiativos e catalogo de proventos. |
| 21.14 | Parcial: SpotPortfolio/RacSpotPortfolioService e planejamento de tesouraria; conciliacao de proventos e reinvestimento opt-in pendentes. |
| 21.15 | Pendente evidencia de projecoes de proventos sustentaveis com fiscal/custos/inflacao e separacao anunciado/estimado. |
| 21.16 | Parcial: RacFinancialGoal e RacFinancialGoalPlanning; cadastro persistente Web, liquidez e acompanhamento integrado pendentes. |
| 21.17 | Parcial: RacFinancialGoalPlanning projeta cenarios negativos, contribuicoes, custos, inflacao e deficit real sem autorizar negociacao; impostos, acompanhamento real e homologacao pendentes. |
| 21.18 | Parcial: ResearchSourceStore, ResearchSourceCandidates, ResearchSourceReviewStore e FinancialSourceCatalog; catalogo unificado multi-dominio pendente. |
| 21.19 | Parcial: ResearchSourceReliability, ResearchLicenseStore, ResearchDiscoveryEvidence e custodia; qualidade, quarentena e verificacao independente integral pendentes. |
| 21.20 | Pendente evidencia de Compliance Engine jurisdicional integrado. Nenhuma interpretacao juridica inferida da existencia de controles de risco. |
| 21.21 | Pendente evidencia de monitoramento regulatorio versionado, revisao humana e registro no Brain. |
| 21.22 | Parcial: RacResearchPromotionGate e IndependentResearchDeterioration; aposentadoria integrada Factory/DNA/Shadow/Guardian pendente. |
| 21.23 | Parcial: gates de pesquisa/validacao e monitoramento; ciclo persistente completo com reconciliacao/revogacao e preservacao de historico pendente. |
| 21.24 | Parcial: RacSafetyMonitoringService, RacRecoveryObjectiveAssessment, PaperStopRecovery e LucasExchangeHealthAnalysis; continuidade transversal com todos os tipos de falha pendente. |
| 21.25 | Parcial: PaperRecoveryPlan, PaperRecoveryApproval, ProductionRiskGate, RacOrganizationSuccessionPolicy; exercicios integrados, RPO/RTO, quarentena e rollback homologados em conjunto pendentes. |
| 21.26 | Parcial: RacRobustnessDashboardReport, RacShadowDashboardReport e relatorios especialistas. Cadencias Web configuraveis completas pendentes. |
| 21.27 | Parcial: relatorios cientificos, financeiros, carteira e auditoria existentes. Consolidacao de todos os dominios, PDF/Excel/CSV, segregacao e notificacao homologada pendentes. |
| 21.28 | Parcial: politicas de risco e metas existentes. Perfil multifatorial versionado pelo proprietario e interface unificada pendentes. |
| 21.29 | Pendente homologacao integrada PAPER de todas as capacidades; nenhuma inferencia de prontidao operacional. |
| 21.30 | Pendente ativacao controlada modular; manter autorizacao separada e rollback. |

## Incremento independente 21.04-21.05

RacScientificFamilyProtocol amplia, sem substituir, ResearchExperimentIdentity, IndependentResearchFreeze, IndependentResearchWindow, IndependentResearchArchiveEvidence, IndependentResearchGate e o teste de sinais existente de RacShadowOverfitDiagnostics.

- Manifesto canonico da familia completa (1 a 240 hipoteses), com configuracoes baseline/stress do catalogo existente, texto predeclarado, hashes de freeze, manifesto historico, janela, data e regra de teste. Hash deterministico; alteracao da familia, criterios ou texto exige outra identidade.
- Avaliacao recebe identidade esperada do caller confiavel; rechaca alteracao da familia, pares divergentes e registros inesperados. Os seis meses da janela V1/V2 devem estar encerrados; dados por mes e custo devem corresponder aos freezes e digests existentes.
- O teste primario descritivo de sinais sobre o custo pessimista utiliza o ajuste Bonferroni por TODAS as hipoteses predeclaradas. Reutiliza o gate independente para metricas, amostra, custos e risco; nao reduz familia a vencedores.
- Retem linhas negativas, invalidas e ausentes no resultado. Familia incompleta nao divulga p-valores parciais nem selecao positiva. Mesmo resultado favoravel e apenas DESCRIPTIVE_HUMAN_REVIEW_ONLY, sem promocao, sem negociacao, sem validacao cientifica automatica.
- O hash nao e carimbo temporal confiavel. Origem do manifesto, replay independente dos arquivos, registro anterior imutavel em Brain, independencia dos meses, vieses, benchmark, testes de integracao e homologacao permanecem bloqueantes. Sem novo endpoint, banco, worker, IA externa, ordem ou instalacao.

Proveniencia: o mesmo ativo/mes utiliza um unico hash de arquivo em todas as hipoteses e nos dois cenarios de custo. Digests individualmente validos, mas com fontes conflitantes, invalidam as hipoteses afetadas e a familia inteira.

## Evidencia de testes locais

- RED inicial: CS0246 pela ausencia da classe proposta, testes escritos antes do codigo.
- GREEN inicial: 31/31 testes selecionados, incluindo 5 novos.
- RED adicional: um teste comprovou aceitacao indevida de dois hashes de arquivo conflitantes, apesar de cada registro ter digest individual valido.
- GREEN final Release, -m:2: 32 aprovados, zero falhas, zero skips, DOTNET_EXIT=0; seis casos novos e 26 testes de regressao de gates, freeze, arquivo, overfit e manifesto existentes.
- Build dos projetos dependentes concluido sem warnings novos. Dados exclusivamente sinteticos, nenhuma consulta externa, replay operacional, ordem, IA externa ou mudanca de schema.
- Suite ampla integrada necessita evidencia separada.
