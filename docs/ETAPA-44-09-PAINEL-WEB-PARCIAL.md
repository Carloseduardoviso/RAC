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
