# RAC University — captura explícita de demanda de liderança (08.16.14 / 16.05)

## Escopo técnico

POST /api/admin/university/leadership-demand-receipts, somente proprietário autorizado
(RacWalletOwner) e CSRF X-RAC-CSRF: 1. Corpo JSON limitado a 512 bytes, três campos exatos
maxDirectReports e maxOutstandingTasks (inteiros canônicos de 1 a 1000), captureAcknowledged=true.
Sem query, corpo comprimido/chunked, parâmetros extras, campos duplicados ou autorização implícita.
Não há captura automática nem leitura para gerar propostas por esta rota.

O mesmo arquivo append-only existente OrganizationLeadershipDemandEvidence (migration
20261222181839, apenas código) recebe os bytes V1 determinísticos de uma transação
Serializable com bloqueio exclusivo RAC_ORGANIZATION_PROVISIONING; proprietário/sessão revalidados
antes e imediatamente antes do commit. Contagens de fila SQL Pending/Running exatas por vínculo
e caixa/comprimento, cadastro e reservas limitados a 500 linhas cada na captura autenticada.
Limite de 256 KiB de JSON UTF-8 e 500 documentos no arquivo autenticado; repetição exata é idempotente,
payload anterior conflitante, futuro, excessivo, schema ausente ou rotas inválidas falham fechadas
sem truncamento. Mantido o formato V1 e os consumidores históricos.

O retorno explícito contém somente SHA-256 do recibo, Created, dois limites declarados, total de
líderes, total de tarefas abertas, total de líderes acima dos limites e status
DECLARED_THRESHOLDS_METADATA_ONLY. Nenhuma identidade, nome, descrição, ator, registro de reserva
ou memória privada é retornado. A evidência V1 existente conserva apenas metadados de cadastro,
vínculos, contagens e reserva, sem nomes/descrições. O SHA-256 prova correspondência de conteúdo,
não assinatura, autoria persistida, disponibilidade, política aceita, competência ou aprovação
independente. As seis flags availabilityVerified, registrationAuthorized, trainingAuthorized,
certificationAuthorized, activationAuthorized e tradingAuthorized permanecem false.

## Evidência isolada

RED: 10 falhas esperadas HTTP 404 da rota ausente. Testes LocalDB descartável GUID,
login fictício e Kestrel loopback. Escopo de teste: CSRF, owner, corpo, captura concorrente,
identidade V1 via leitor, fila modificada, registro histórico conflitante/futuro/excessivo,
limites de fila/arquivo e sessão revogada/esquema ausente.

Regressao ampla inicial: 46/47, unica falha de expectativa de GET nao mapeado (403 do middleware em vez de 404/405). Ajuste somente em fixture, assert zero escritas antes de POST. GREEN final: 15/15 testes de captura, leitura, arquivo e ciclo de lideranca, sem falhas; Release compilou. Todos os 47 casos distintos aprovados entre as duas execucoes e zero bancos de recibo residuais. Logs stage0816-leadershipreceipt-red.log, -green.log e -final.log.

## Pendências

Interface manual da University; revisão independente e disponibilidade real; formação/competência
e evidência prática autenticada; homologação operacional. Nenhuma alteração de agentes,
propostas, credenciais, reservas, filas, ordens, políticas ou autorização financeira.
Nenhum deploy, push, aplicação de migration operacional ou captura real.
