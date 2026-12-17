# Etapa 44.09 — Painel Web documental de melhorias (parcial)

Data: 2026-12-17. Implementacao local, nao publicada.

## Componentes

- `src/RAC.Web/wwwroot/improvements.html`: painel com indicadores, busca e filtro por estado, tabela de propostas e secoes de observacoes e experimentos.
- `src/RAC.Web/wwwroot/improvements.js`: consulta apenas GET de API com cookie de sessao, verifica invariantes de modo somente leitura e renderiza textos com `textContent` (sem HTML de origem executavel).
- `src/RAC.Api/RacImprovementDashboard.cs`: rota GET `/api/improvements/dashboard` autorizada exclusivamente a administradores ou revisores de risco via `RacRiskReviewer`; interpreta o registro e relatorios de triagem, avaliacao e priorizacao, bem como experimentos e observacoes documentais. Falhas ou divergencias retornam HTTP 503 e nao dados parciais. A resposta nunca afirma aprovacao, homologacao, verificacao independente ou operacoes financeiras autorizadas.
- `src/RAC.Web/Program.cs`: proxy acrescenta apenas esta rota GET a lista permitida; nao existe POST/PATCH/DELETE de melhorias.
- `src/RAC.Web/wwwroot/index.html`: atalho `Melhorias` no painel de sessao.
- `tests/RAC.Tests/RacImprovementDashboardTests.cs`: testes para estado consultivo, dados invalidos, report inconsistente, duplicidade e ausencia de arquivo.

## Limitacoes e proxima entrega

A origem e o diretorio `docs/` do repositorio local; os relatorios devem existir e estar reconciliados, sem atualizacao automatica neste painel. O historico exibe observacoes e protocolos declarados; **nao** e uma trilha de alteracoes de status ou aprovacoes humanas auditadas. A tela Web e estatica e pode ser aberta sem autenticacao, mas a API protegida nao retorna os registros sem sessao autorizada. Ainda faltam implantacao, teste autenticado ponta a ponta, testes negativos reais HTTP 401/403, persistencia de transicoes com trilha imutavel e workflow formal de aprovacao/rejeicao, todos sob revisao humana.

Nenhuma transacao REAL/TESTNET, instalacao, implantacao, migracao de banco, commit, push ou mudanca de permissoes foi executada.

## Atualizacao de desenvolvimento - 2026-12-17

- 44.09.01: testes HTTP de painel com cookies sinteticos (401 anonimo, 403 operador, 503 para revisores autorizados com documentos indisponiveis, no-store); validacao de sessao real e retorno 200 ponta a ponta pendentes.
- 44.09.02: RacImprovementDecision valida parecer humano APROVAR/REJEITAR, identidade, justificativa de 20 a 2000 caracteres e estado TRIAGEM; nenhum direito financeiro.
- 44.09.03: RacImprovementDecisionStore persiste parecer interno em rac.ImprovementDecisions (migration 20261217170649_ImprovementDecisionAudit), com ID, SHA-256 da proposta apresentada pelo painel, revisor, papel, justificativa e data UTC; verifica usuario ativo e papel no SQL, exclui identidade de agente, recusa versao divergente e parecer duplicado por revisor/versao. A migration inclui indice unico, restricoes e trigger de UPDATE/DELETE; EF tambem recusa alteracoes e exclusoes rastreadas.
- Testes direcionados RacImprovement: 15 aprovados, zero falhas, zero ignorados (22,91 s total; 6 s de testes). Integracao LocalDB em banco temporario isolado: migration, registro de parecer, recusa de digest divergente e duplicidade, bloqueio SQL direto de UPDATE e DELETE (erro 51006), preservacao de estado TRIAGEM e limpeza do banco testado.
- Limites: parecer nao altera status, nao aprova implementacao nem concede acesso financeiro. Digest abrange a proposta exibida pelo painel, nao atesta todo o arquivo de origem. Trigger nao protege contra administradores que possam desabilita-lo, TRUNCATE ou DDL; restricoes de privilegios e backup/auditoria independente ainda necessarios. Sem endpoint de escrita, interface, workflow de transicoes, ou migration aplicada em banco operacional.


## Atualizacao 44.09.04 - API de parecer humano - 2026-12-17

- Rotas protegidas por sessao RAC: GET /api/improvements/{proposalId}/review, GET /api/improvements/{proposalId}/decisions e POST /api/improvements/{proposalId}/decisions. Apenas Administrator ou RiskReviewer ativo no banco, sem identidade de agente. POST exige CSRF, JSON restrito, limite de 16384 bytes, digest SHA-256 e justificativa; historico limitado a 100 registros com indicador de truncamento.
- Teste HTTP usando Kestrel local, cookie emitido pelo login RAC real e banco SQL LocalDB descartavel: anonimato 401, operador 403, usuario desabilitado 401, CSRF ausente 403, digest divergente e duplicado 409, campo extra e decisao invalida 400, leitura 200, parecer 200, historico auditado e status TRIAGEM inalterado. Invariantes de nao autorizacao financeira e de transicao verificados.
- Regressao direcionada RacImprovement: 15 testes aprovados, 0 falhas, 0 ignorados. Nenhuma migration aplicada em banco operacional; sem alteracao de flags financeiras.
- Pendente: proxy Web restrito, interface de parecer, testes de navegador/proxy, homologacao independente, workflow de transicoes e implantacao. Painel documental continua somente leitura; a API de parecer nao concede aprovacao de implementacao.
