# Etapa 08.16.05.06 - Diagnostico operacional de autenticacao

## Implementacao

- O painel administrativo agora oferece um campo de senha temporaria e o botao "Testar autenticacao e memoria" para cada agente.
- A credencial e enviada somente por HTTPS ao endpoint administrativo `POST /api/admin/agents/{agentId}/diagnostics`, com sessao administrativa, CSRF e `Cache-Control: no-store`.
- O endpoint valida a credencial pelo `RacAgentCredentialStore`, exige que o agente autenticado corresponda ao agente selecionado e confere a funcao esperada (Ana/COORDINATION, Rebeca/RESEARCH, Carlos/RISK).
- Consulta a memoria individual autenticada e retorna apenas contagens de mensagens/tarefas. Nenhum conteudo de memoria, token ou hash e retornado.
- A interface limpa o campo de credencial ao terminar a solicitacao. Nao ha persistencia no navegador, localStorage ou logs de aplicacao adicionados.
- O proxy Web permite somente os tres IDs e a rota diagnostics, mantendo allowlist, sessao, CSRF e limite de corpo existentes. Endpoints /api/agents/me permanecem bloqueados pelo proxy.
- `tradingAuthorized=false` em todas as respostas. O diagnostico nao emite nem revoga credenciais e nao altera estado de negociacao.

## Testes

- Teste de integracao cobre acesso anonimo (401), credencial correta para Ana (200), papel esperado, autenticacao, acesso a memoria e ausencia de autorizacao de trading.
- Teste tambem verifica que usar a credencial de Ana no diagnostico da Rebeca retorna 401.
- Validacao JavaScript com `node --check` e `git diff --check` executadas.
- Resultado direcionado: 3 testes aprovados inicialmente; apos adicionar caso anonimo explicito, teste de homologacao aprovado (1/1).
- Regressao completa: 862 aprovados, 0 falhas, 6 ignorados (868 total), exit code 0.
- Imagens Release API e Web reconstruidas; containers rac-isolated-api-1 e rac-isolated-web-1 recriados. Nove containers em execucao; API, Web e SQL Server saudaveis.
- Validacao pelo proxy HTTPS: `/api/health`, `/agent-admin.html` e `/agent-admin.js` retornaram HTTP 200; POST anonimo ao endpoint diagnostics com CSRF retornou HTTP 401.
- Verificacao do JavaScript publicado confirmou a presenca do botao de diagnostico.
- Homologacao manual autenticada dos tres agentes pelo novo botao ainda pendente: as credenciais anteriores foram revogadas apos a homologacao de expiracao. Requer nova ativacao temporaria e emissao pelo administrador.

## Limites

- O diagnostico operacional precisa ser executado no painel com credenciais temporarias vigentes e nao compartilhadas no chat.
- O endpoint nao permite ler o conteudo das memorias, apenas contagens para comprovar acesso isolado.
- Nenhuma autorizacao financeira, Binance, Spot ou Testnet e habilitada.
