# MVP 1.6.3.8 - Retentativas HTTP idempotentes na revisao PAPER

Data: 2026-12-10. Onda A / P0. Escopo da API consultiva `/api/paper/recovery-decision`.

- `PaperRecoveryDecisionService.RecordAsync` retorna `Receipt(Recorded, Duplicate)`; `Duplicate=true` sinaliza repeticao autenticada do mesmo revisor, versao, recomendacao e justificativa, sem segunda gravacao.
- Endpoint HTTP devolve `recorded=true` e `duplicate=true/false` com contrato de seguranca preservado (`unlockPermitted=false`, `paperRunning=false`, `realOrdersEnabled=false`); a UI diferencia recomendacao nova de retry.
- Homologacao HTTP contra API direta e proxy Web em bancos SQL descartaveis: retentativa sequencial, quatro retentativas HTTP simultaneas, revisor independente, estado bloqueado, saldo e versao imutaveis, inexistencia de ordens Testnet e evidencias auditadas.
- Validacao: `node --test tests/frontend/paper-risk-review.test.js` (3 aprovados); `dotnet test tests/RAC.Tests/RAC.Tests.csproj --no-restore --filter 'FullyQualifiedName~PaperRecoveryDecisionServiceTests|FullyQualifiedName~ProductionRiskPolicyHttpHomologationTests' --verbosity quiet` (9 aprovados), sem falhas.
- Limite de aceite: testes selecionados, nao regressao integral; nenhuma autorizacao operacional, de ordens reais ou desbloqueio do PAPER.

Proximo trabalho: priorizar subetapas leves e verificaveis do cronograma mestre, respeitando dependencias e seguranca.
