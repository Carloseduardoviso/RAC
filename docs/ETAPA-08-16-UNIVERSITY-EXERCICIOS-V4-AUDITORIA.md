# RAC University — laboratório V4 de auditoria e coordenação
## 08.16.06 / 16.04 / 16.05 / 16.21

RacOrganizationTrainingExerciseV4 é um catálogo separado e não cumulativo.
Valida plano canônico e executa somente os quatro módulos de auditoria e
coordenação nele presentes. Outros módulos permanecem NOT_VERIFIED nesta
versão. V1/V2/V3 não são chamados nem modificados e mantêm os contratos/digests.

| Módulo | Exercícios sintéticos executáveis |
| --- | --- |
| EVIDENCE_INTEGRITY | RacVersionedAgentEvent.Validate: envelope canônico, conteúdo adulterado, versão incorreta e timestamp não canônico. |
| AUDIT_TRAIL | RacGovernanceFeedbackTrail.Start/Append/Inspect: cadeia declarada de correção, âncora ausente, autor auto-revisor bloqueado, revisão declarada com âncora e cadeia adulterada. |
| INDEPENDENT_REVIEW_AND_COORDINATION | RacIndependentReviewerScreening e RacScientificReviewConsensus: declaração sem prova independente, revisor interno, documentação ausente e consenso duplicado/ambíguo. |
| TASK_AND_EVIDENCE_RECONCILIATION | RacAnaReportReview e RacAnaEvidenceBatch: contagem completa fictícia, exclusão de correlação alheia/antiga/futura, conflito e deduplicação do lote com escopo preservado. |

Todos os 16 casos usam fixtures determinísticas, data fixa, dados e referências
de teste. Os rótulos estáticos de hierarquia existem apenas para exercitar as
políticas de roteamento em memória; nenhum agente real é invocado, nenhum
ator/revisor autenticado é inferido, nenhuma mensagem é enviada. Os envelopes
não são enviados nem armazenados e as cadeias de feedback não substituem
custódia, autenticação, revisão independente ou evidência operacional.

Cada caso inclui entrada explícita, esperado, observado e comparação.
O formato RAC_TRAINING_EXERCISE_V4 / EXERCISE_SIMULATION_ONLY possui digests
próprios; o verificador reexecuta e compara cada campo, rejeitando fabricação
mesmo quando todos os hashes são recalculados. AgentExecutionVerified,
TrainingApproved, CertificationAuthorized, ActivationAuthorized e
TradingAuthorized permanecem false. Sem conversão em observação de treinamento.

Não executa V1/V2/V3, rede, SQL, I/O do laboratório, política financeira,
risco operacional, preço, estratégia, sinal, ordem, prova de autoria ou permissão.

## Evidências

RED: CS0103 pela classe V4 ausente (stage0816-exercisev4-red.log). GREEN Release: 23/23 testes, 0 falhas/ignorados, exit 0, 5,6452 s (stage0816-exercisev4-green.log); regressão focada somente em V4 e nas funções
puras relevantes, sem execução dos outros catálogos.

## Pendências

Consumidor API/Web separado somente após avaliação conjunta. Competência real,
autoria, evidência autenticada, avaliação independente, continuidade operacional
e homologação permanecem pendentes. Nenhuma migration, deploy, push, ordem
ou alteração operacional.
