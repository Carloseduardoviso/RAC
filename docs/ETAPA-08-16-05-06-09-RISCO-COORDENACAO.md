# Etapa 08.16.05.06.09 — Risco e coordenação

Endpoints internos GET `/api/agents/me/coordination/review` e `/api/agents/me/risk/review` protegidos pelas políticas RacAgentCoordination e RacAgentRisk. Serviços opcionais ausentes retornam 503; agentes sem competência recebem 403. Nenhuma permissão financeira concedida.

O handler Bearer registra recusas de autorização com identidade, padrão de rota e método, sem tokens, corpo ou query string.

Testes direcionados RacAgent: 29 aprovados, zero falhas. Testes HTTP com credenciais reais em banco descartável verificam a matriz de acesso; serviços consultivos ausentes na fixture retornam 503 para o agente autorizado. A execução consultiva com serviços ativos e a persistência operacional dos logs ainda não foram homologadas.

Regressão completa: 871 aprovados, zero falhas, 6 ignorados (877 total). Build Release Docker aprovado. Somente API recriada; nove containers em execução, API/Web/SQL saudáveis, HTTPS health 200. SQL operacional consultado sem escrita: três agentes REGISTERED, zero credenciais não revogadas, 4 ordens preexistentes, zero TestnetOrders e Enabled=0. Homologação consultiva autenticada e verificação operacional dos logs permanecem pendentes.
