# Etapa 38 - Governanca corporativa: inventario e escopo independente

Data: 2026-12-22. Fonte: ETAPA-24-43-PLANO-DIRETOR.md, secao 38, RAC-MASTER-PLAN.md, ETAPA-18-GOVERNANCA-AUTONOMIA.md e ETAPA-22-INTELIGENCIA-CORPORATIVA.md. Onda A/P0 e E/P4 conforme dependencias. Todos os pacotes de alto nivel permanecem sem homologacao integral; mapa conservador, sem conversao de existencia de codigo em aceite.

| Pacote | Convergencia existente localizada | Lacuna e criterio conservador |
|---|---|---|
| 38.01 Constitution, politica, etica, autonomia | 18.09/10/26/27; ProductionRiskGate, RacOrganizationCapacityPolicy, RacOrganizationEvaluationPolicyChange | Integracao de politica/autonomia, vigencia, aprovacao independente e rollback; nao duplicar politica da 18. |
| 38.02 Parliament, Board, CEO e contestacao | 18.06-08/11-12, 22.28; RacScientificReviewConsensus, RacIndependentReviewerScreening, RacOrganizationHiringReview | Quorum, dissenso e conflito de interesse corporativo autenticados, veto de risco; nao conceder poder por votacao. |
| 38.03 Mission Control, Project Manager, Master Plan | 18.24-25, 22.04-08; RacProjectDeliveryPlanning, RacMasterProjectDeliveryAdapter | Evidencias auditadas e aceite por ID, responsaveis reais e dependencias; reutilizar DAG/progresso 22, nao reimplementar. |
| 38.04 Compliance, decisao e aprovacoes | RacHumanScientificDecision, RacOrganizationHumanApprovalStore, RacImprovementDecisionStore, RacImprovementTransitionPolicy, ResearchAbstentionAudit | Correlacao corporativa, segregacao, independencia e custodia autenticada; trilha de feedback pode ser inspecionada sem aprovar mudanca. |
| 38.05 Feedback humano versionado sem alteracao unilateral | Pareceres por artefato em RacHumanScientificDecision; mudancas de politica especifica em RacOrganizationEvaluationPolicyChange | Faltava contrato isolado de revisao/correcao/retirada de feedback que nao e proposta de aprovacoes nem modifica politica. Primeiro incremento direcionado a essa lacuna. |
| 38.06 Consolidacao e homologacao isolada | MasterRequirementProgress, Master Plan, inventarios 18/19/22 | Seis pacotes revisados neste inventario; responsaveis e estimativas concretas ainda requerem validacao/aceite, testes de integracao e homologacao independente; nao alterar Master automaticamente. |

O escopo de 38.05/04 nao deve duplicar o motor de autonomia, Parlamento, risco, permissoes, DAG de projetos ou seguranca operacional. Toda aprovacao/mutacao de politica continua fora deste contrato, sob autoridade real do proprietario e veto independente.

## Incremento 38.05/38.04 - trilha consultiva de declaracoes de feedback

RacGovernanceFeedbackTrail vincula um thread ao tipo de assunto (POLICY/DECISION/PROCESS), ID canonico, versao e SHA-256 do artefato exato. Guarda somente referencias/digests declarados, nao o texto do feedback ou artefatos privados. COMMENT inicia a versao 1; CORRECTION e WITHDRAWAL exigem mesmo autor e papel humano declarados, predecessor atual, timestamp crescente e nova evidencia de feedback. Retirada encerra feedback ativo sem apagar historico. APPROVE e demais acoes de politica/decisao nao fazem parte do contrato.

Inspecao conservadora recalcula cada hash, exige sequencia integral, identidade de thread, assunto/versao atuais, predecessor e tempos coerentes. Ancora declarada exige a contagem e head exatos para identificar omissao de sufixo ou fork, com digest de evidencia distinto do artefato e feedback. Parecer de auditor declarado deve ser independente do autor, posterior a ancora e vinculado ao mesmo head e referencia de ancora; reutilizacao de artefatos e autoauditoria nao passam. Tudo e bounded (maximo 1000 entradas).

Mesmo a trilha consistente retorna DECLARED_AUDIT_REVIEW_REQUIRED; declaracoes nao autenticam pessoas, cargo, independencia do auditor, custodia ou instante real de captura. Feedback ativo representa estado declarado da trilha, nao aceite da politica. Flags FeedbackAuthenticated, IndependentAuditAuthenticated, PolicyChangeAuthorized, DecisionAuthorized, PrivilegeChangeAuthorized, TradingAuthorized e DeploymentAuthorized sempre false. Sem endpoint, store ou schema; integracao futura exige fonte autentica de versao vigente, ancora externa confiavel, identidade humana e auditor, append atomico com comparacao de head e auditoria sem alteracao retroativa. Nenhum mecanismo existente de autonomia, veto, projetos/master ou seguranca foi modificado.

## Evidencia

TDD RED em RAC-Stage38-RED.log, exit 1, CS0246 por ausencia de RacGovernanceFeedbackTrail, somente apos duas leituras de CPU abaixo de 80% (79%,26%; 10,77 GiB livres, testhost zero). Quatro casos novos verificam correcao/retirada, autoauditoria, mudanca de papel, falso APPROVE, edicao apos retirada, versao antiga, adulteracao, fork/sufixo omitido, predecessor stale, evidencia repetida, ancora ausente e timestamps futuros, sem conferir permissoes.
GREEN final RAC-Stage38-GREEN.log: Release -m:2, 28/28 aprovados (4 novos e 24 regressoes de parecer cientifico, independencia, aprovacao organizacional e transicao de melhoria), zero falhas/ignorados, exit 0. Guard CPU: 25%,22%, 10,78 GiB livres, sem testhost anterior. Nenhuma suite geral concorrente. Sem homologacao integral ou mutacao operacional.
