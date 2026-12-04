# RAC — Etapa 08.16.05.17.05 — Heartbeat dos 12 traders PAPER

A arquitetura tem um motor PAPER compartilhado, não 12 workers separados. O serviço RacPaperTraderHeartbeat vincula cada um dos 12 símbolos à identidade fixa market-{ativo} existente no RacOrganization e RacMarketSymbols, sem aceitar identidades livres.

No ciclo do motor, os símbolos efetivamente avaliados são anotados em memória temporária. Somente após o checkpoint SQL atômico dos cursors, decisões e fills, e desde que a conta não esteja em RiskLocked, cada símbolo avaliado recebe observação de sucesso em memória. Sem execução (carteira pausada, startup sempre pausado, bloqueio de risco ou falha no portão de memória) nenhum trader recebe novo heartbeat. Símbolos não avaliados não recebem sinais, mesmo se outros tiverem sucesso. Um ciclo que falha antes do checkpoint não anuncia sucesso; a falha global é tratada pelo worker PAPER existente, que interrompe o motor e exige revisão humana.

O monitor não grava credenciais, payloads financeiros ou dados privados. Não muda OrganizationMembers, não habilita Paper Running, Testnet nem trading real. Não constitui 12 processos independentes nem disponibilidade 24/7; cada status de sucesso se refere apenas a uma avaliação persistida. Sem endpoint administrativo ou Grafana nesta etapa.

Testes de mapeamento e isolamento dos 12 símbolos, bloqueio de símbolos desconhecidos e duplicados, execução interrompida antes de network/ordens quando a memória exige ACTIVE, e recuperação que mantém carteira pausada. Testes direcionados: 6 aprovados e 0 falhas. Regressão completa: 901 aprovados, 0 falhas, 6 ignorados, total 907 (04/12/2026, 080001325ADPLAN).
