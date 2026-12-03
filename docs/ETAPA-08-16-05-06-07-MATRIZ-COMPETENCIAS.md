# Complemento 08.16.05.06.07 — Matriz de competências e acesso mínimo

## Matriz implementada

- Ana (`ana` / `COORDINATION`): `coordination`, `collective.review`, `memory.individual.read`, `scientific.assessment.record`, `organization.lifecycle.review`.
- Rebeca (`rebeca` / `RESEARCH`): `research`, `collective.review`, `memory.individual.read`, `evidence.inspect`, `bibliography.inspect`, `scientific.assessment.record`.
- Carlos (`carlos` / `RISK`): `risk`, `collective.review`, `memory.individual.read`, `evidence.inspect`, `scientific.assessment.record`, `risk.assessment`.

## Segurança

- As capacidades são derivadas exclusivamente do par fixo ID/função autenticado no banco e inseridas como claims `rac_agent_capability` pelo esquema Bearer.
- Par desconhecido ou divergente resulta em lista vazia (fail-closed).
- Políticas nomeadas `RacAgentCoordination`, `RacAgentResearch`, `RacAgentRisk` e `RacAgentEvidenceInspection` exigem o esquema RacAgent e a claim de competência correspondente.
- GET `/api/agents/me/permissions` expõe somente as competências do próprio agente autenticado.
- A resposta declara explicitamente `financialTrading=false`, `realOrders=false`, `testnetOrders=false`, `walletAdministration=false` e `credentialAdministration=false`.
- A rota foi adicionada à allowlist nominal do proxy Web. Nenhuma rota genérica foi liberada.
- Rotas de revisão coletiva já existentes permanecem compartilhadas entre os três líderes; não houve alteração de seu contrato nesta etapa.

## Testes

- Testes unitários cobrem as três matrizes, competências exclusivas, capacidades compartilhadas e combinações inválidas.
- Teste HTTP de homologação verifica o endpoint de permissões para Ana e a ausência de capacidades de pesquisa/risco.
- Testes direcionados: 10 aprovados, 0 falhas, 0 ignorados.
- `node --check` e `git diff --check` aprovados.
- Regressão completa: 871 aprovados, 0 falhas, 6 ignorados (877 total), exit code 0.
- Build Release da API: 0 avisos e 0 erros. Build Release do Web: 0 avisos e 0 erros.
- Imagens Docker Release da API e Web reconstruídas; containers recriados com imagens de rollback preservadas (`pre-competencies-20261203`).
- Nove containers em execução; API, Web e SQL Server saudáveis.
- Verificação HTTPS no proxy: `/api/health` HTTP 200 e `/api/agents/me/permissions` anônimo HTTP 401.
- Nenhuma migration ou alteração de dados operacionais foi necessária.

## Limite importante

Esta etapa estabelece a matriz de competências, claims e políticas nomeadas. A aplicação de cada política a novos endpoints de execução específica deverá ocorrer junto da integração correspondente; os fluxos compartilhados de revisão não foram restringidos artificialmente. Nenhuma competência concede carteira, administração de credenciais, ordens Testnet ou operações reais.
