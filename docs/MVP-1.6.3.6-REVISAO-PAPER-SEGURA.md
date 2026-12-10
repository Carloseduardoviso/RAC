# MVP 1.6.3.6 — Veto a evidências inseguras na revisão PAPER

Data: 2026-12-10. Onda A / P0. Escopo: recomendações consultivas de recuperação, sem desbloqueio ou negociação.

- Serviço `PaperRecoveryDecisionService`: recusa novas recomendações auditáveis se `TestnetExecutionState.Enabled` estiver ativo, se existirem ordens Testnet registradas ou se qualquer posição PAPER possuir quantidade não positiva ou símbolo vazio.
- Mantidas exigências anteriores: sessão com papel de revisor, justificativa, versão de conta consistente, conta parada e bloqueada, transação serializável e nenhuma execução/autorização operacional.
- Três cenários de integração SQL descartável adicionados em `PaperRecoveryDecisionServiceTests`: Testnet habilitada, ordem Testnet existente, posição PAPER inválida. Em todos os cenários a conta permanece bloqueada e não há evento de decisão registrado.
- Validação local em `DESKTOP-MI73RHO`: `dotnet test tests/RAC.Tests/RAC.Tests.csproj --no-restore --filter 'FullyQualifiedName~PaperRecoveryDecisionServiceTests|FullyQualifiedName~ProductionRiskPolicyHttpHomologationTests' --verbosity quiet`: **7 aprovados, 0 falhas, 0 ignorados**. Esse resultado não é uma regressão integral.
- Próxima verificação: avaliar duplicidade/idempotência da auditoria e limites de comprimento de evidências; manter PAPER bloqueado até revisão humana independente, sem habilitar Testnet/REAL.
