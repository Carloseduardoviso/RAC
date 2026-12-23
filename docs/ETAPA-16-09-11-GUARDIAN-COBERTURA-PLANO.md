# 16.09-11 - Guardian: preflight de cobertura independente declarada

Base 3ee7316. ProductionRiskGate/RacSafetyMonitoringService ja protegem operacao; MiguelIntegrityAudit reconcilia valores/movimentos/posicoes; IndependentResearchFreeze, ResearchExperimentReplay e ResearchFailureDiagnostics verificam experimentos especificos; RacGovernanceFeedbackTrail valida declaracoes encadeadas. Nenhum desses comprova cobertura independente conjunta das seis categorias de auditoria. Nao alterar gate, limites, autorizacao, agentes, operacao ou regras financeiras.

## Incremento consultivo e sintetico
- Plano congelado define autor, instante UTC antes das decisoes, idade maxima de evidencias e tolerancia decimal objetiva de metrica. Itens exatos 6..200, IDs canonicos unicos, produtor declarado e cutoff; seis categorias fechadas DECISION, ORDER, DATA, EXPERIMENT, PERMISSION e CONFLICT_COMPLIANCE. Nao ler registros reais.
- Evidencia declarada vincula item/categoria/produtor, instante de disponibilidade de entrada <= cutoff e captura posterior a decisao, nunca futura e dentro da idade maxima, digest de fonte e artefato de auditoria, resultado booleano; metrica declarada versus recomputada exigida apenas para EXPERIMENT. Falha, omissao, excesso, duplicata, reuse de digest, divergencia, vazamento temporal ou troca de identidade bloqueia revisao. Compartilhar fonte pode ser legitimo, mas duplicar artefato de auditoria nao.
- Digest canonico ordenado de plano e evidencia, sem texto livre, payload, credenciais, saldo nem comandos. Revisao de terceiro declarado distinta de autor e produtores, digest vinculado exato, artefato distinto, posterior as capturas, atual e aprovado. Nenhum dado autentica a pessoa, custodia ou populaçao completa. Mesmo cobertura valida retorna somente DECLARED_COVERAGE_READY_FOR_HUMAN_REVIEW.
- Todas as flags de autorizacao, autenticacao, enforcement, ativacao e operacao falsas. Nunca confunde declaracao com bloqueio aplicado ou auditoria operacional. Sem persistencia, API, worker ou modelo real.

## TDD
RacGuardianCoveragePreflightTests: oito testes definidos, sem acesso a DB/rede. Cobertura/flags; plano invalido; omissao/excesso/duplicata/reuse; leakage/captura invalida; falha/metricas; independencia/frescura/digest; canonicalizacao; identidade/shape. RED antes de implementar, GREEN mediante slot. Regressao seletiva de MiguelIntegrityAudit/Governance/Research, sem alterar politica existente.

## Demais lacunas desta frente
16.27 exige inventario separado de ambientes, isolamento de identidades e credenciais; 16.28 integracao Command Center com RBAC/MFA e confirmacao real; 16.29 homologacao integrada com provas independentes PAPER e zero custo externo; 16.30 aceite humano, monitoramento/rollback e ativacao explicitamente autorizada. Nao declarar nenhuma conclusao dessas a partir de preflight.

## Evidencia de implementacao
- RED PID16644: cache-only restore 0; teste exit1 CS0234/CS0246 esperado (preflight ausente).
- GREEN PID32028: CPU73/43, RAM livre ~9 GiB, HEAVY0. Build Release e 23/23 testes aprovados, 0 falhas/ignorados, 540 ms (oito novos + 15 regressoes filtradas).
- Codigo puro RAC.Application/RacGuardianCoveragePreflight.cs. Nao altera DB, DI, paines, gate, risco, permissao, modelo, credencial ou ordem. Hash de cobertura canonico e metricas em formato invariante; resultado limita-se a diagnostico e declaracao.
- A cobertura esperada nao e inventario autenticado, valores declarados/recomputados nao sao mediçoes independentes verificadas pela aplicacao, e nenhuma revisao declara autoridade real. 16.09-11 continuam parciais ate coleta, custodia, integracao Guardian, revisao independente e homologacao PAPER.

## Reuso com Etapa 08
- 08.05-08.09 e 08.10-15: reproduzir evidencias, gates, resultados negativos, hipoteses rastreaveis e ciclo de pesquisa; o preflight detecta omissao, leakage e divergencia declarada, nao substitui os ensaios historicos nem validacao prospectiva.
- 08.16.07/11/16/18/19: metricas e criterios auditaveis, privilegio minimo, segregacao/revisao independente, desempenho e conformidade; reusar o diagnostico Guardian, preservar os gates existentes.
- 08.16.12/22/23: continuidade, veto independente, SQL/PAPER e aceite anterior a ativacao; representam criterios externos ao preflight. Nenhuma mudanca em hierarquia, delegacao, privilegios ou ambiente autorizada por este resultado.
- O escopo compartilhado 08/16 nao duplica componentes e nao marca checklist mestre.
