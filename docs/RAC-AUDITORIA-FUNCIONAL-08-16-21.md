# Auditoria funcional 08.16.21

Data: 2026-12-21. Base: afdced7. Estado: PARCIAL.

CapacityPolicy limita agentes e unidades, exige demanda consecutiva e cooldown. CapacityReader consulta reservas e politicas persistentes. ComputeBudgetStore e EvaluationPolicyStore registram alteracoes com identidade e transacoes serializaveis. API exige RacWalletOwner; teste HTTP confirma bloqueio de operador e acesso de administrador. Guarded provisioning valida demanda atual, historico e reserva atomicamente.

Testes: RacOrganizationCapacityPolicyTests, RacOrganizationCapacityReaderSqlTests, RacOrganizationComputeBudgetSqlTests, RacAgentHomologationHttpTests, RacOrganizationEvaluationPolicyHttpTests, RacOrganizationGuardedProvisioningSqlTests: 9 aprovados, 0 falhas, 0 ignorados, exit 0. LocalDB temporario e HTTP loopback.

Lacunas: RegisterWithinPersistedPolicyAsync sem consumidor em src; caminhos legados sem a mesma protecao; medicao real de consumo e exclusividade da identidade do proprietario nao comprovadas. Aceite humano pendente. Checklist preservado. Sem operacoes reais.
