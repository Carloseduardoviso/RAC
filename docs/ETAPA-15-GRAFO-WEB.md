# Etapa 15 - revisao por requisito e painel departamental consultivo

Base b011d01 (main limpa no inicio; trabalho isolado). Escopo: entrega incremental
15.22 e fronteira 15.25 para consulta Web do endpoint existente 15.16. Nao e
homologacao integral; nenhuma ordem, credencial, ACL, schema ou deploy.

As listas historica (ETAPA-15-RAC-BRAIN.md) e expansao (RAC-MASTER-INVENTARIO.md)
possuem os mesmos 30 IDs desmarcados. O inventario ETAPA-15-INVENTARIO-TECNICO.md
mapeia componentes sem provar criterios completos. O quadro distingue evidencia
existente de lacunas, atualizado pelo reader SQL e API owner-only 05bfcb6:

| ID | Evidencia tecnica existente | Falta para aceite integral |
|---|---|---|
| 15.01 | RacBrainKnowledgeGraph, reader SQL, API owner-only | Contratos ingestao/eventos, disponibilidade e integracao total |
| 15.02 | Nenhum adaptador Graphify comprovado | Projeto exato, origem/licenca/versao e ensaio offline autorizado |
| 15.03 | MasterAudit, MasterDependencyInventory, mapeamento tecnico | Extracao estrutural por commit segura, API/esquemas e fato/inferencia |
| 15.04 | Grafo tipado; registro SQL departamental restrito | Grafo institucional multi-fonte, semantica e reconciliacao |
| 15.05 | MasterRequirementProgress, MasterAudit, docs e Git | Memoria tecnica persistente autenticada |
| 15.06 | RacIndividualMemoryReader, RacCollectiveMemoryHistoryReader | Eventos/contexto integrados e validados |
| 15.07 | ResearchKnowledgeStore/Record, ResearchSourceStore | RAG/embeddings locais, citacoes e dependencia 13 |
| 15.08 | RacTaskLifecycle, ResearchEngineCatalog, RacImprovementTransitionPolicy | Procedimentos homologados versionados/pre-condicoes |
| 15.09 | PaperLedgerAssessment, MiguelMovementReconciliation, RafaelCapitalGrowth | Memoria por conta/ambiente conciliada |
| 15.10 | ResearchExperimentCatalog/Replay, IndependentResearchGate, ResearchHypothesisBacklog | Estrategias ligadas a evidencias com aceite |
| 15.11 | Hierarquia, cadastro departamental SQL, grafo de membros | Competencias/delegacoes/historico autorizados e completos |
| 15.12 | ResearchFailureDiagnostics, RacResearchCustodyIncidentInventory | Registro central correlacionado e distincao perda/falha |
| 15.13 | ResearchHypothesisBacklog, RacScientificReviewChecklist | Causas revisadas, evidencias contrarias e incerteza |
| 15.14 | ImprovementExperiments, ImprovementPeriodicReview, RacCollectiveMemoryReview | Ciclo integrado de licoes de falha e reversao |
| 15.15 | IndependentResearchGate, ResearchForecastCalibration, RacShadowSixMonthValidation | Evidencia independente fora da amostra e custo |
| 15.16 | GET owner-only autenticado, rechecagem SQL de sessao/role, DTO metadata | Permissoes por agente/departamento, eventos, confirmacoes e versao operacional |
| 15.17 | RacAnaMemoryAwareAdvisoryCycle, RacCollectiveMemoryReviewStore | Licoes em procedimentos homologados sem autoalteracao |
| 15.18 | ResearchFailureDiagnostics, PaperMonitoringPolicy | Incidencias reais, agrupamento e alertas medidos |
| 15.19 | Deduplicacao, hash snapshot, quarentena de conflitos | Consolidacao persistente, retencao, origem autenticada |
| 15.20 | RacCollectiveMemoryReviewStore, RacCollectiveMemoryLeadershipReview | Estados/versionamento persistentes e rollback integral |
| 15.21 | MasterCli, RacTaskLifecycle | Jobs idempotentes por commit/evento autorizado e atraso medido |
| 15.22 | API de grafo metadata departamental; Web ainda sem rota/pagina no baseline | Incremento atual: mapa consultivo, origem e filtro; impacto de mudancas e fontes amplas ainda pendentes |
| 15.23 | RacAnaMemoryAwareAdvisoryCycle | Chat RAG/Ollama com modelo validado, ACL e citacoes |
| 15.24 | RacLeadershipPerformance, RacMetaEvaluation | Indicadores intelectuais reais e painel medido |
| 15.25 | API owner-only, rechecagem SQL Serializable, escopo e DTO restritos | ACL operacional ampla, conta/ambiente, criptografia/retencao e teste de injecao integrados |
| 15.26 | Backup-RacSql.ps1, RacBackupCrypto.psm1, Test-RacSqlBackupRestore.ps1 | Restore do indice integrado com RPO/RTO comprovados |
| 15.27 | Validade temporal, hashes, quarentena e RacCollectiveMemorySourceVerifier | Bytes/origens reais, contradicao semantica e revisao independente |
| 15.28 | RacOrganizationDrainPolicy, RacCollectiveMemoryHistoryReader | Revogacao operacional e preservacao autorizada/retencao |
| 15.29 | Ensaios isolados de grafo/API e regressao main 1935 aprovados, 15 opt-in ignorados | Homologacao PAPER integrada, falhas/restore/ACL/cobertura, latencia e custo medidos |
| 15.30 | Politicas de controle existentes; sem ativacao | Aceite, monitoramento e reversao por modulo autorizados |

## Incremento proposto

- Separar proxy literal do catch-all; somente GET canonicamente
  /api/admin/brain/department-graph?departmentId=<1..80 lowercase ASCII let/dig/hyphen>&limit=<1..500>.
  Sem corpo, aliases, escapes, duplicacao, ordem diferente, parametros extras, redirects ou headers de identidade.
- API continua autoridade do cookie RAC.Session (apenas cookie validamente
  formado encaminhado). Nenhum token do cliente, nova permissao ou bypass.
  Rejeitar status inesperado, corpo de erro, DTO desconhecido ou inconsistente,
  tipo/content encoding indevido, corpo >1 MiB; budget total 45s incl. stream e
  cancelamento do caller. No-store para sucesso e falhas selecionadas.
- DTO exato do endpoint atual: departamento consultado, no maximo limit membros +
  raiz, uma relacao MEMBER_OF por AGENT, base DECLARED_FACT, proveniencia REGISTRY
  comum, hashes e janela UTC, quatro flags false. Nao inventar autoria ou
  autenticacao de conteudo. Nenhuma memoria livre, segredo ou outro tipo.
- Pagina propria acessivel, link admin oculto por padrao, revalidacao de
  /api/auth/me antes de consulta, consulta explicita, escopo e filtro local de
  membros, relacoes e proveniencia declarada; textContent, limpar ao falhar,
  expirar ou esconder a pagina, abortar fetch e nao reutilizar snapshot via bfcache.
  Sem bibliotecas, Graphify ou ingesta. Um grafo de cadastro simples (estrela)
  nao prova mapeamento institucional, impacto ou homologacao.
- TDD: testes de DOM e HTTP loopback com fixtures inteiramente sinteticas; nenhum
  acesso API real, DAL, credencial, migration ou worker.
- Proximo gate: RED HTTP em build Release de baseline antes de prod; GREEN e
  regressao Web apos implementacao. Nenhum aceite marcado no checklist.

## Evidencia de preparacao

Node --check de ambos testes passou. RED DOM: NODE_EXIT=1, falha esperada por
script Brain Web ainda inexistente, stage15-brain-web-dom-red-20261222.log.

## Resultado efetivo e revisao

- RED DOM: cinco testes falharam pelo script ausente, NODE_EXIT=1. Sintaxe dos dois testes aprovada.
- RED HTTP: restore offline e build Release exit 0; GET literal esperado 200 retornou 404 na fixture Web; NODE_EXIT=1. Log stage15-brain-web-http-red-20261222.log.
- GREEN: Release exit 0 (0 avisos, 0 erros), cinco testes DOM e um HTTP aprovados, zero falhas/ignorados; NODE_EXIT=0. Log stage15-brain-web-green-20261222.log. HTTP 46,089s incluindo fluxo lento de 52s interrompido pelo prazo total de 45s e cancelamento do caller.
- Regressao final: configuracoes Debug, Homologation e Release exit 0; todos os 46 testes Node Web aprovados, zero falhas/cancelados/ignorados, NODE_EXIT=0, 138,828s, serial. Inclui 0 e 500 membros (1 e 501 nos), limite/cross-scope, duplicatas, headers spoofados, status 401/403, redirect, corpo excessivo anunciado/chunked, tipo invalido, conexao interrompida, DTO desconhecido, flags false, streaming, abort, expiracao, filtro local, bfcache e testes de rotas existentes. Log stage15-brain-web-regression-20261222.log.
- Revisao: proxy dedicado mapeia apenas GET literal e restringe RawTarget, body e sessao RAC.Session; API permanece autoridade, nenhum header de identidade encaminhado. No-store nos resultados, resposta de erro vazia, sem Set-Cookie upstream. JsonDocument de profundidade/bytes limitados e escopo/membros/proveniencia exatos, recusa chaves duplicadas/desconhecidas, sem streaming de resposta parcial. Cancelamento ligado ao caller e limite de 45s cobre cabecalhos e corpo; nenhum retry.
- Pagina responsiva, links de navegacao ocultos por padrao e visiveis para administrador com canViewWallet; sessao reavaliada antes de cada GET. Nenhum dado no HTML inicial. TextContent, filtro local, limpeza em falha/expiracao/pagehide e invalidacao de consulta pendente; nenhum token, persistencia no navegador, acesso a memoria privada ou efeito operacional. Contagens e hashes representam a resposta validada, nao comprovam origem ou aceite independente.
- Integracao tecnica parcial de 15.22 e defesa adicional 15.25; sem prova de mapa institucional multi-fonte, impacto de mudancas, Graphify/RAG ou navegacao autenticada no ambiente operacional. Nao foi feito deploy, migration, push, consulta de registros reais ou uso de credenciais reais. Nenhum requisito foi marcado integralmente homologado.