# Etapa 08.16.05.06.08 — Aplicação efetiva das competências

## Políticas aplicadas aos endpoints

- `RacAgentIndividualMemory`: leitura da memória individual do próprio agente; disponível às três lideranças.
- `RacAgentCollectiveReview`: fila coletiva, replay coletivo, revisão coletiva, replay/avaliação científica, pacote de revisão humana, declarações independentes, consenso e leitura do histórico de avaliações; disponível às três lideranças.
- `RacAgentResearch`: inspeção bibliográfica coletiva; exclusiva de Rebeca.
- `RacAgentScientificAssessment`: registro de avaliação científica; permitido às três lideranças. Ana registra a avaliação de coordenação; Rebeca e Carlos registram as avaliações especializadas.

Todas as políticas vinculam explicitamente o esquema Bearer `RacAgent`, exigem identidade autenticada e a claim `rac_agent_capability` correspondente. A matriz de claims é produzida no servidor a partir do ID e função validados no banco.

## Verificação de isolamento

- Ana recebe HTTP 403 ao tentar acessar a inspeção bibliográfica exclusiva de Rebeca.
- Rebeca passa pela política de pesquisa e pode alcançar o endpoint bibliográfico.
- Os testes de memória individual continuam demonstrando isolamento por agente.
- O POST de teste inclui o cabeçalho CSRF obrigatório (`X-RAC-CSRF: 1`), para separar corretamente a validação de CSRF da autorização por competência.
- Endpoints de administração de credenciais e homologação permanecem protegidos por `RacWalletOwner`, não por permissões dos agentes.
- Nenhuma permissão de negociação, carteira ou administração financeira foi concedida.

## Testes

- Testes direcionados de autorização e homologação: 7 aprovados, 0 falhas.
- Teste de rota valida os nomes das políticas e o esquema de autenticação.
- Regressão completa: 871 aprovados, 0 falhas, 6 ignorados (877 total).
- Build Release da API e Web: 0 erros e 0 avisos.
- Imagens Docker API/Web reconstruídas e containers recriados; imagem anterior preservada como `pre-effective-policy-20261203`.
- Nove containers em execução; API e SQL saudáveis. Web permaneceu saudável.
- Verificação HTTPS pelo proxy: `/api/health` HTTP 200; `/api/agents/me/permissions` sem credencial HTTP 401.
- Nenhuma migration ou alteração de dados operacionais foi necessária.

## Limites

Os endpoints de revisão compartilhada continuam acessíveis às três lideranças. A inspeção bibliográfica foi separada por competência de pesquisa. A aplicação de competências a outros módulos de execução e decisões de risco deverá acompanhar as próximas integrações específicas, sem presumir permissões não previstas na matriz.
