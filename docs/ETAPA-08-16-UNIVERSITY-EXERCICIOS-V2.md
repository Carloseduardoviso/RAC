# RAC University — laboratório especializado V2 (08.16.06 / 16.04 / 16.05 / 16.21)

## Desenvolvimento funcional

RacOrganizationTrainingExerciseV2 executa funções puras já existentes com fixtures
determinísticas e relógio fixo; não apenas descreve exercícios. Reutiliza V1 para
validar plano canônico e executar os 13 casos comuns, sem modificar sua implementação,
contrato, digests ou verificador. V2 acrescenta exatamente quatro módulos especializados:

| Módulo V1 | Exercícios V2 |
| --- | --- |
| PUBLIC_DATA_INTEGRITY | Proveniência ausente/desconhecida (ResearchSourceReliability), bid/ask cruzados e volume negativo (DanielMarketDiscovery). |
| COVERAGE_AND_STALENESS | Observação velha/futura, duplicata rejeitada e preservação de observações rejeitadas na cobertura (DanielMarketDiscovery e DanielResearchSnapshot). Nenhum ranking emitido. |
| READ_ONLY_HEALTH | Observação saudável PUBLIC, ambiente REAL rejeitado, observação futura e velha (LucasExchangeHealthAnalysis). |
| TIMEOUT_AND_RECOVERY | 429, ausência de resposta, latência/incerteza de relógio e avaliação de uma segunda observação saudável após a primeira indisponível (LucasExchangeHealthAnalysis). Não dispara recuperação operacional/retry. |

Cada cenário inclui entradas sintéticas explícitas, resultado esperado fixo,
resultado observado da política e comparação objetiva. Os módulos não contemplados
permanecem NOT_VERIFIED; não é criado plano para executor desconhecido. O relatório
Version RAC_TRAINING_EXERCISE_V2, Mode EXERCISE_SIMULATION_ONLY, possui digests de
entradas/resultados e evidência de conteúdo. O verificador reexecuta o catálogo
determinístico e compara todos os campos; rejeita versões divergentes, planos
incompatíveis, resultados, inputs ou expectativas falsificados mesmo com rehash.

As flags AgentExecutionVerified, TrainingApproved, ActivationAuthorized e
TradingAuthorized continuam false. Nenhum resultado vira TrainingPolicy.Observation;
nenhum agente executa treinamento. O código não acessa SQL, rede, memória privada,
saldo, API de corretora ou ordens; símbolos e observações são fixtures, sem
recomendação, sinal, estratégia selecionada ou prova de capacidade/competência real.
O cenário de segunda observação apenas avalia função pura, não recupera serviço.

## Evidência

RED: CS0103 pela classe V2 ainda ausente (stage0816-exercisev2-red.log). GREEN Release: 29/29 aprovados, 0 falhas/ignorados, exit 0, 5,2619 s (stage0816-exercisev2-green.log). Testes focados exclusivamente puros
de V1/V2, TrainingPolicy, CompetencyCertification e funções reutilizadas. Nenhuma
execução operacional, credencial, deploy, push ou migration foi feita.

## Pendências

Consumidor manual University do laboratório sintético (incremento posterior),
demais módulos especializados, execução real autenticada de prática, critérios
independentes, custódia e homologação. Não declarar treinamento, certificação
ou etapa integralmente concluídos.
