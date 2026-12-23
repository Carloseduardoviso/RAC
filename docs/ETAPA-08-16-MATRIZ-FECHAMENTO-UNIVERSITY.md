# Etapas 08 e 16 - matriz de fechamento por requisito e proximo incremento

Base revisada: 05bfcb6082af1a8c2a4119dc4ffd9b5c178b18cf (22/12/2026). O inventario de expansao inclui apenas 11 subetapas da etapa 08 (08.16.13-23) e 30 da etapa 16 (16.01-30), todas ainda desmarcadas. A lista historica 08.16.01-12 tambem esta toda desmarcada na origem e nao integra o denominador de 11. Esta matriz aponta evidencia documental e lacunas; nao e uma nova lista de aceites nem substitui o inventario oficial. Nenhum checklist foi marcado e nenhum percentual inventado. Regressao consolidada em 05bfcb6 ja registrada: 1935 aprovados, 15 opt-in ignorados, zero falhas; teste nao substitui criterio de aceite.

Legenda: T = mecanismo tecnico documentado/testado; D = desenvolvimento/integracao faltante; H = evidencias operacionais ou homologacao independente faltantes. Uma linha pode ter T, D e H simultaneamente.

## Etapa 08 - pesquisa (historico)

| Requisito | Evidencia tecnica | Lacuna de aceite |
|---|---|---|
| 08.01 | Catalogo versionado, CLI offline 288/480 entradas, 21 testes (ETAPA-08-01) | H: aceitar catalogo operacional, nao prova rentabilidade |
| 08.02 | Memoria imutavel, 144 recuperados e 2880 sinteticos (ETAPA-08-02) | H: desempenho e uso operacional |
| 08.03 | Versionamento REPLAY_V1, manifesto, SQL e concorrencia (ETAPA-08-03) | H: uso/validacao independente |
| 08.04 | Hash de resultados, V2; V1 nao convertido (ETAPA-08-04) | H: autenticidade independente |
| 08.05 | 144/144 reais reproduzidos em leitura isolada (ETAPA-08-05) | T no escopo, nao equivale a prospectiva |
| 08.06 | Janela temporal V1/V2 estrita (ETAPA-08-06-07) | H: dados futuros e autoridade independente |
| 08.07 | Gate rejeita janela adulterada, 42 testes (ETAPA-08-06-07) | T no escopo, H: uso operacional |
| 08.08 | 10368 historicos, resultados negativos custodiados (ETAPA-08-08) | H: ausencia legitima de candidato aprovado |
| 08.09 | Backlog de hipoteses diagnosticas, 17 testes (ETAPA-08-09) | H: hipoteses nao sao validacao |
| 08.10 | Freeze V2 real preservado e reproduzido (ETAPA-08-10-15) | H: conclusao da janela |
| 08.11 | Coletor idempotente, preflight 0/12 (ETAPA-08-10-15) | H: coleta de meses completos (jan-jun/2027) |
| 08.12 | Aprovacao consultiva vinculada a evidencia e identidade (ETAPA-08-10-15) | H: parecer real e independente |
| 08.13 | Retrospectivo rejeitado (ETAPA-08-10-15) | H: rentabilidade independente ainda nao demonstrada |
| 08.14 | Gate e recomendacao consultiva de Ana bloqueiam (ETAPA-08-10-15) | H: estrategia qualificada |
| 08.15 | PAPER corretamente bloqueado (ETAPA-08-10-15) | H: continuidade com estrategia qualificada |

## Etapa 08.16 - organizacao historica e expansao

| Requisito | Evidencia existente | Desenvolvimento / homologacao pendente |
|---|---|---|
| 08.16.01 | OrganizationRegistry, 21 integrantes, lifecycle append-only e testes SQL | H: migracoes correntes no ambiente autorizado, identidade e reinicio autenticados |
| 08.16.02 | Factory/ProvisioningStore e executores iniciais | D/H: executores homologados para competencias novas, prova de limite de autoridade |
| 08.16.03 | DemandReader, capacidade e deduplicacao em SQL | D/H: fontes de oportunidades, orquestracao e observacao |
| 08.16.04 | HiringReader/Review, propostas guardadas e revisao declarativa | D/H: fluxo autenticado Ana/Rebeca/Carlos e revisao independente |
| 08.16.05 | Memoria individual, coletiva, proveniencia, replay e historico, revisao negativa, recuperacao em processos | D/H: compartilhamento/ACL efetiva, origem autorizada, reinicio integral |
| 08.16.06 | TrainingPolicy/Reader/Exercise/AssessmentStore, 42 testes treino, integridade e idempotencia 8/8 | D: API/UI de curriculo e ligacao Brain; H: pratica real, revisor independente/custodia e certificacao |
| 08.16.07 | LeadershipPerformance e criterios de risco/custo | D/H: fontes de metricas e revisao integrada |
| 08.16.08 | Orcamento, reserva, cooldown e politica persistentes | D/H: equipe temporaria validada e limites reais de capacidade |
| 08.16.09 | DrainReader e SuccessorPolicy, preservacao PAPER/lifecycle | D/H: desativacao/reativacao autorizadas e prova de continuidade |
| 08.16.10 | Painel de agentes, heartbeat e escritorio virtual | D/H: sincronizacao da hierarquia/cadastro atualizada e observacao autenticada |
| 08.16.11 | AgentCredentials, SQL permissions probe, idempotencia, audit | H: permissoes reais/restart, menor privilegio efetivo |
| 08.16.12 | Testes SQL/recovery e homologacao antiga 03/12 | H: regressao do ciclo e restauracao/operacao autorizada dos modulos novos |
| 08.16.13 | Hierarchy e testes de validacao | D/H: cargos dinamicos/persistencia, impedir ciclos em todas as escritas |
| 08.16.14 | LeadershipDemandReader/Archive e SHA custodiado | H: coleta autentica de demanda, custo e pareceres independentes |
| 08.16.15 | LeadershipProposalReader/Archive e preflight | D/H: executor, revisor autenticado e ativacao autorizada |
| 08.16.16 | LeadershipPolicy e suces. consultiva | D/H: mudanca de estado autorizada, revisao de risco, treino verificado |
| 08.16.17 | DepartmentStore SQL + API/painel | H: evidencia de autorizacao operacional/ciclo completo de departamentos sem afetar historico |
| 08.16.18 | Preflight autenticado, scope regression tests | D/H: delegacao integrada com identidade executora/revisao independente |
| 08.16.19 | LeadershipPerformance | D/H: metricas integradas, qualidade, custos, risco/conformidade e parecer |
| 08.16.20 | Department assignments persistentes e Web consultiva | D/H: reestruturacao autorizada/office e historico sob concorrencia |
| 08.16.21 | ComputeBudget/Reservation, EvaluationPolicy/Changes | H: capacidade/cooldown em operacao, autorizacao do proprietario |
| 08.16.22 | DrainReader, SuccessionReader/HTTP/Web/browser e integridade de treinamento | D/H: continuidade/memoria/certificacao independente e execucao autorizada |
| 08.16.23 | LifecycleReviewReader: proposta atual/stale, treino negativo, recovery e dreno em laboratorio SQL | H: ciclo completo autenticado, promocao/delegacao/certificacao, restauracao/rollback e PAPER qualificado |

### Subetapas historicas adicionais
- 08.17: ETAPA-08-17-HOMOLOGACAO-AGENTES registra 21 testes e HTTP anonimo; sessao real, credenciais e comunicacao pendentes.
- 08.18: rotas de homologacao temporaria, lease e revogacao implementados; implantacao e prova autentica distintas.
- 08.19: deploy controlado registrado em 03/12 com versao 121d225 e rollback. Nao atesta implantacao atual.
- 08.20: expiracao automatica de tres lideres comprovada historicamente em RAC_Isolated em 03/12; sem verificacao Bearer real e isolamento de memoria. Preservar evidencia sem repetir ativacao nem expor segredo.

## Etapa 16 - evolucao organizacional
Fonte: ETAPA-16-EVOLUCAO-ORGANIZACIONAL e ETAPA-16-INVENTARIO-TECNICO (mapa de 30 requisitos); matriz atualizada pelos incrementos de 08 e Brain. Nenhum requisito fechado integralmente aqui.

| Requisito | Evidencia / componente reutilizavel | Lacuna |
|---|---|---|
| 16.01 | WalkForward, MarketRegime, Replay | D: simulacao probabilistica integrada, H: validacao |
| 16.02 | FrozenDecisionAudit/shadow | D: alternativas contrafactuais, inclusive nao operar, custos e dados temporais |
| 16.03 | TrainingPolicy, Reader, Exercise | D: API/UI University e licoes Brain validadas; incremento atual API |
| 16.04 | Exercise de seguranca/risco/recovery | H: pratica isolada por identidade e avaliacao independente |
| 16.05 | Modulos especializados por papel | D/H: especializacao por demanda e executores homologados |
| 16.06 | CompetencyCertification e AssessmentStore declarado | H: execucao pratica, criterios pre-declarados, custodia, certificacao/revogacao independente |
| 16.07 | LeadershipPolicy e SuccessionPreview | D/H: progressao autorizada com segregacao/competencia |
| 16.08 | Policy e certificacao declarada verifica expiracao/revogacao | D/H: reciclagem e revogacao efetivas |
| 16.09 | ProductionRiskGate/SafetyMonitoring | D/H: Guardian integrado e fiscalizacao independente de metas |
| 16.10 | CollectiveMemoryReview/DecisionStore/RecoveryApproval | D/H: auditoria independente ampla incluindo permissoes |
| 16.11 | Freeze/Replay/FailureDiagnostics | D: deteccao integrada de vieses/fraude; H: revisao |
| 16.12 | MasterAudit/ImprovementRegistry | D: integracao Brain/Graphify, criterios segredos e custo |
| 16.13 | MasterDependencyInventory/Audit | D: analise continua somente leitura vinculada a commit, custodia |
| 16.14 | ImprovementExperiments/OwnerKeyPolicyLab | D/H: workflow supervisionado isolado com revisao humana |
| 16.15 | Git/tooling master | H: GitLab/CI/MR autorizados; sem push/merge remoto/autonomo |
| 16.16 | Quality Gate nao comprovado | D/H: Sonar por escopo/MR real; servico autorizado |
| 16.17 | inventario de dependencias | D: SBOM/licencas/vulnerabilidades/rollback supervisionado |
| 16.18 | SafetyMonitoringService/dashboard | D: War Room Web integrado com RBAC; H: incidentes |
| 16.19 | PaperStopRecovery/RecoveryObjectiveAssessment | D/H: runbooks integrados e recuperacao autorizada |
| 16.20 | LeadershipPerformance/PaperPerformanceMath | D: painel por funcao/agente/estrategia/departamento; H: fontes reais |
| 16.21 | Policy de lideranca/treinamento | D/H: benchmarks por papel e avaliacao independente |
| 16.22 | AgentCommunication/TaskLifecycle, credenciais | D/H: contratos versionados, idempotencia, Brain e identidade efetiva |
| 16.23 | Integracao MCP nao comprovada | D: avaliar necessidade, allowlist, schemas e isolamento; sem instalar |
| 16.24 | Mensageria reaproveitavel | D: avaliar A2A, autenticacao, limites e beneficio sem duplicacao |
| 16.25 | DanielDiscovery/GabrielRanking | D: Alpha integrado ao laboratorio multi-dominios |
| 16.26 | ExperimentPlan/WalkForward/Freeze | H: vantagem liquida independente com custos/amostra, sem garantia de lucro |
| 16.27 | LocalDB descartavel, recovery e replay | D/H: isolamento comprovado por ambiente, ativacao separada |
| 16.28 | Dashboard/ImprovementDashboard | D: Command Center integrado, RBAC e controles criticos |
| 16.29 | Testes isolados por modulo | H: homologacao integrada PAPER de todos os requisitos, sem cobranca externa IA |
| 16.30 | Preflights/gates desativados por padrao | H: criterios objetivos, revisao independente, autorizacao e rollback por modulo |

## Incremento prioritario: University (16.03, apoio a 08.16.06)
Incremento tecnico implementado e validado no escopo isolado. Endpoint GET literal /api/admin/university/curriculum?memberId=canonical, somente RacWalletOwner, sem body/campos extras/aliases/codificacao alternativa. Nao fornecer lista irrestrita nem receber role do cliente. Uma identidade registrada, leitura materializada apenas de id, role e estado. Verificar migracao OrganizationRegistry; revalidar sessao ativa, papel e titular persistidos em transacao serializavel no snapshot, antes/depois da consulta; recusar identidade/funcoes incoerentes e dados indisponiveis. Reutilizar RacOrganizationTrainingPolicy.Create, sem duplicar curriculo. Resposta allowlist: memberId, memberState, role, planId, status, requiredModules, trainingVerified=false, certificationAuthorized=false, activationAuthorized=false, tradingAuthorized=false. Metadados curriculares nao equivalem a treinamento pratico, acesso ao Brain privado, verificacao de declaracoes nem certificacao. Sem evidencia/segredo no payload. Erros genericos 401/403/400/503 e no-store, inclusive falha SQL durante autenticacao; middleware escopado, rotas adjacentes inalteradas.

Seis testes HTTP preparados em RacUniversityCurriculumHttpTests: papeis, inscrito pendente, query malformada, schema/SQL indisponiveis, sessao revogada/expirada/rebaixada, role persistido incoerente. Cada teste usa banco LocalDB novo com GUID e descarte; sem ordens ou migracao operacional. RED confirmou rota ausente; implementacao posterior ao resultado. GREEN incluiu regressao focada SQL/politica/autenticacao/adjacentes; regressao main apos integracao pelo coordenador. Novo painel Web e licoes Brain validadas sao entregas posteriores. Sem homologacao integral e sem alteracao de flags, operacao, credenciais, risco ou deployment.

### Evidencia da API University (22/12/2026)

- RED Release: restore somente cache local, RESTORE_EXIT=0; seis testes novos falharam pela rota ausente (HTTP 404 em vez de 401, 400, 200 ou 503), DOTNET_EXIT=1, 37,3423 segundos de testes; CPU 30/17%, RAM 9,98/10,04 GiB. Log stage08-16-university-red-20261222.log.
- GREEN Release: 24/24 aprovados, zero falhas/ignorados, DOTNET_EXIT=0, 56,3866 segundos. Seis testes novos e regressoes Brain HTTP, Succession HTTP, TrainingReader/Policy, CompetencyCertification e filtro RacAuthenticationTests; serial xUnit MaxParallelThreads=1. CPU 26/42%, RAM 9,14/9,14 GiB. Log stage08-16-university-green-20261222.log. A fixture University GREEN usa DataProtection efemera, identidades/credenciais sinteticas, LocalDB GUID isolado, ledger de migracao alterado somente no teste negativo e falha SQL artificial somente na fixture. Consulta somente leitura ao catalogo LocalDB confirmou zero bancos RAC_UNIVERSITY_HTTP_TEST_ remanescentes.
- Curriculo de Daniel e especialista virtual pendente conferido com modulos esperados e PlanId da politica canonica. Papel persistido conflitante de fundador rejeitado em 503. Autoridade de sessao logada existente, owner e sessao rechecados no mesmo snapshot. Middleware global apenas chama a fronteira escopada; outras rotas passam inalteradas. Nenhuma inscricao, declaracao, treino, certificacao, ativacao ou operacao financeira feita pela API. Acesso apenas ao curriculo escolhido, sem materializar nomes, senha, memoria, historico, evidencias ou credencial do banco.
- Testes focados nao comprovam a suite integral da main pos-merge. Ainda faltam configuracao Web consultiva com proxy de escopo explicito, licoes do Brain validadas e homologacao independente dos requisitos. Nenhum checklist, porcentagem, migration operacional, flag, segredo, deployment ou push alterado.
