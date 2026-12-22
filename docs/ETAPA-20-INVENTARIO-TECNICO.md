# Etapa 20 - Inventario tecnico e contrato de evento versionado

Data: 2026-12-22. Base worktree isolada: ec95c9f. Fonte: ETAPA-20-INTELIGENCIA-SISTEMICA.md e mapa de convergencia RAC-MASTER-PLAN.md. Os 30 IDs sao o denominador desta etapa, nao percentual de homologacao. Codigo existente e candidato a reutilizacao, nao prova operacional.

| ID | Evidencia/estado tecnico | Lacuna para aceite |
|---|---|---|
| 20.01 | Parcial: RacAgentCommunication, RacAgentMessageStore, RacAgentTaskStore, RacSpecialistDispatcher e RacAnaAdvisoryWorker. | Integracao Brain/mercados/risco/seguranca/infra autenticada e resiliente, sem ponto unico de falha. |
| 20.02 | Incremento parcial: RacVersionedAgentEvent cria envelope v1, identidade idempotente por rota/correlacao/seq e SHA256 de payload com timestamp. RacAgentMessageStore tem persistencia e deteccao de colisao; RacTaskLifecycle limita tentativas/leases. | Persistencia do envelope, outbox atomico, autenticacao/autorizacao, ordenacao duravel, retry/dead-letter, telemetria e integracao. |
| 20.03 | Incremento parcial: selecao limitada por destinatario, prioridade de RiskNotice, ordenacao por stream/seq, duplicatas identicas colapsadas e conflito rejeitado; reutiliza RacAgentCommunication. | Competencias e permissoes autenticadas, dedup persistente, backpressure e prevencao de ciclos em workflows. |
| 20.04 | Parcial: RafaelCapitalAnalysis, RafaelAllocationCapacity, RacTreasuryPlanning, RafaelAuditedResearchAllocation. | Integrar saldo liquidado, metas, reservas, impostos e riscos por carteira apos 10/11. |
| 20.05 | Parcial: RafaelCapitalDistribution, RafaelFinancialHealth, SamuelLiquidityCapacity, RacTreasuryPlanning. | Otimizacao com restricoes de concentracao/correlacao/risco, caixa e dados independentes. |
| 20.06 | Parcial: modelos de capital/segregacao PAPER, ledger e RacTreasuryPlanning. | Distribuicao virtual reconciliada por carteira, impedir dupla alocacao/transferencia. |
| 20.07 | Parcial: SamuelBookDepth, SamuelBinanceDepthClient, SamuelLiquidityAnalysis, BrokerPublicMarketRegistry. | Microestrutura multi-mercado autorizada, volume profile/fluxo/anomalias e qualidade historica. |
| 20.08 | Parcial: livro/volume e ResearchMarketRegime. | Estudo estatistico point-in-time de fluxo de ordens e qualidade temporal; sem afirmacao causal indevida. |
| 20.09 | Parcial: SamuelLiquidityCapacity, PaperExitLiquidityAudit, PaperExecutionAudit e PaperLiquidityStressAudit. | SOR e Execution Intelligence (10/17), preenchimentos parciais, latencia, custo e reconciliacao. |
| 20.10 | Parcial: ResearchHypothesisBacklog, ResearchFailureDiagnostics, ResearchContextAnalysis. | Metodologia causal explicita com confundidores/cenarios sem confundir associacao com causalidade. |
| 20.11 | Parcial: ResearchExperimentReplay, IndependentResearchGate, ResearchLeadershipReview. | Desenho causal, premissas, confundidores/sensibilidade, dados point-in-time e Brain. |
| 20.12 | Parcial: ResearchExperimentIdentity, ResearchExperimentExecutionIdentity, ResearchStrategyCatalogStore. | Strategy DNA permanente por mercado/autor/status e responsaveis, historia integrada. |
| 20.13 | Parcial: ResearchExecutionManifest, ResearchExecutionManifestStore, IndependentResearchFreezeStore e RacResearchPromotionGate. | Genealogia/versoes imutaveis com ancestralidade/datasets/codigo/testes/rollback, Strategy Factory. |
| 20.14 | Parcial: RacCollectiveMemoryStore, RacCollectiveMemoryReader, RacCollectiveMemoryHistoryReader. | Classificacao por horizonte/ciclo de vida transversal, Brain e quarentena duravel. |
| 20.15 | Parcial: RacCollectiveMemoryReview, RacCollectiveMemoryProvenanceReader, RacCollectiveMemorySourceVerifier. | Consolidar duplicidade/contradicao sem perder historia, revisao independente. |
| 20.16 | Parcial: RacCollectiveMemoryAuditReader, ResearchAbstentionCustodyJournal, RacCollectiveMemoryHistoryReader. | Retencao/expiracao/arquivo/exclusao autorizada, protecao de auditoria e recuperacao. |
| 20.17 | Parcial: RacSpecialistSchedulePlan, RacSpecialistDispatcher, RacIntegratedWorkflowSqlTests, RacAnaAdvisoryCycle. | Fluxos versionados configuraveis, gates de risco, sem bypass. |
| 20.18 | Nao demonstrado: telas RAC.Web existentes; editor visual de workflows nao localizado. | Editor de componentes permitidos, simulacao, revisao/publicacao sem codigo arbitrario. |
| 20.19 | Parcial: RacTaskLifecycle com lease/attempts, RacAgentTaskStore, RacSpecialistDispatcher, PaperRecoveryApproval. | Orquestracao versionada duravel, prazos/backpressure, compensacao autorizada, recovery/auditoria. |
| 20.20 | Parcial: PaperLiquidityStressAudit, PaperRecoveryRiskAssessment, RacSafetyDiagnostics. | Laboratorio de crises multidominio isolado (juros/cambio/contraparte/IA/infra). |
| 20.21 | Parcial: PaperRecoveryRehearsal, PaperExtendedHistoryResearch, RacSyntheticBackupRestoreTests, RacRecoveryObjectiveAssessment. | Cenarios combinados historicos/sinteticos, continuidade, reconciliacao e objetivos integrados. |
| 20.22 | Parcial: compose.yaml, docker-compose.full.yaml, Dockerfile, Dockerfile.web, compose.monitoring.yaml, compose.grafana.yaml. | Comprovar arquitetura privada modular e disponibilidade, sem instalar novos servicos. |
| 20.23 | Parcial: compose.api.sql-secret.yaml, compose.api.dp-encryption.yaml, compose.https.yaml, Backup-RacSql.ps1 e Test-RacSqlBackupRestore.ps1. | Distribuicao com beneficio medido, IaC/rede/segredos/disaster recovery e homologacao. |
| 20.24 | Parcial: RacOrganizationCapacityPolicy, RacOperationalResourcePolicy (17.24/26 consultivo). | Coleta real, scheduler/limites, prioridades, benchmarking, custo/hardware e recuperacao. |
| 20.25 | Parcial: PaperLedgerAssessment, PaperPerformanceMath, RacShadowDashboardReport e MasterValueScorecard (CLI de projeto). | Painel financeiro reconciliado por ambiente/carteira/estrategia/moeda/periodo; nao confundir scorecard de projeto. |
| 20.26 | Parcial: GabrielPerformanceAnalysis, PaperPerformanceMath, ResearchFailureDiagnostics, RacShadowSixMonthValidation. | Metricas completas, metodologia/amostra/benchmark, incerteza/custo computacional/risco de ruina. |
| 20.27 | Parcial: MasterMaturityAssessment e MasterMaturityAssessmentTests (CLI 43.01, niveis de maturidade documental diferentes dos de 20.27). | Reconciliar niveis 1–8 operacionais e evidencias atuais; maturidade nao concede permissoes. |
| 20.28 | Parcial: MasterEvidenceValidator, MasterAudit e MasterMaturityAssessment. | Certificacao independente, validade, regressao e reavaliacao por modulo. |
| 20.29 | Pendente: dependencias funcionais e gate PAPER independente. | Homologacao integrada verificavel, nao somente testes isolados. |
| 20.30 | Pendente: escopo nao autoriza ativacao operacional. | Aceite humano especifico, monitoramento, reversao e ativacao controlada. |

## Incremento 20.02/20.03

P2. Dependencias reutilizadas: 08.16 comunicacao/hierarquia (RacAgentCommunication); persistencia e governanca autentica pendentes. Contrato consultivo de dados, nao novo barramento/servico. SchemaVersion=1; Id estavel pela tupla schema/sender/recipient/kind/correlationId/sequence, sem payload. Mudanca de payload ou data na mesma identidade e conflito; SHA256 de envelope/corpo liga identidade, data UTC e conteudo, mas NUNCA e assinatura/autenticacao. RacAgentCommunication continua autoridade de rota; custodia permanece em seus contratos especializados e e recusada aqui.

Validate reconstitui identidade/digest, rejeita versoes/rotas/alteracoes, timestamps nao canonicos e sequencias UTF-16 malformadas (evita colapsar caracteres distintos em U+FFFD). RacAgentMessage validado permanece compativel com RacAgentMessageStore.Validate; nenhum codigo grava/injeta mensagem. SelectForRecipient e funcao pura de proposta de lote, destinatario exato, maximo 1000 entradas e 1–100 entregas por avaliacao, elimina duplicatas identicas e rejeita colisao. Prioriza RiskNotice, ordena deterministicamente por remetente/correlacao/tipo/seq (intra-stream, nao causalidade global), informa somente excedentes/duplicatas do destinatario. Nao encaminha mensagens, executa tarefas, negocia ou simula aprovacao.

Limites: sem outbox persistente, checkpoint, retry/dead-letter de eventos, autenticacao/autorizacao integrada, distribuicao real por competencias, confidencialidade/assinatura ou prova de entrega. Sequencia fornecida pelo chamador: nao prova continuidade, nao detecta lacunas, nem protege contra reinicio. Store legado nao armazena digest/versionamento; integracao futura deve persistir o envelope transacionalmente sem quebrar IDs existentes. Nenhuma alteracao de banco/schema/API/cronograma gerado.

## Evidencias locais 2026-12-22

- Restauracao de pacotes a partir do cache NuGet local, exit 0. Baseline Release: 12/12 testes de comunicacao, contrato store e lifecycle, exit 0 (stage20-event-baseline-20261222.log).
- RED inicial: CS0246 (classe ausente), exit 1 (stage20-event-red-20261222.log). GREEN inicial: 19/19, 7 novos +12 regressao, exit 0 (stage20-event-green-20261222.log).
- Revisao detectou perda de integridade potencial por substituicao de UTF-16 malformado em JSON. RED autentico: 8/9, 1 falha esperada (string malformada aceita sem excecao); vetor independente v1 aprovado. Correcao usa UTF8 estrito antes de hashing; caracteres suplementares validos permanecem aceitos.
- GREEN final Release: 21/21, 9 novos +12 regressao, zero falhas/ignorados, exit 0, tempo de testes 7,33s; build projetos dependentes aprovado. Logs stage20-event-hardening-red-20261222.log e stage20-event-hardening-green-20261222.log. Vetor independente: ID f5b90e42-8475-904e-bea1-e1d29b199032 e digest 15FFBFC66795FA22B9D4EC17CDC0855E1F69E77FE163D0255ECB08ADD9A3D727.
- Suite integral nao iniciada por coordenacao de CPU com outras frentes; regressao global e integracao real pendentes. O checklist original de 30 IDs permanece sem alteracao. Nenhuma ordem, ativacao, deploy, push, migration ou acesso a banco/servico operacional.
