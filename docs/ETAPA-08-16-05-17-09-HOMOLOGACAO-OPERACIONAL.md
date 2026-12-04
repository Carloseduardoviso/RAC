# Etapa 08.16.05.17.09 — Homologação operacional dos 21 agentes

Data: 2026-12-04. Estado: **em andamento; implantação pendente**.

## Validação realizada

- Cadastro em `RacOrganization`: 3 líderes (Ana, Rebeca e Carlos), 6 especialistas (Daniel, Gabriel, Rafael, Samuel, Miguel e Lucas) e 12 traders PAPER (BTC, ETH, SOL, BNB, XRP, ADA, DOGE, AVAX, LINK, DOT, TRX e LTC).
- Teste `RacAgentHomologationHttpTests` aprovado: 1/1. Verifica a rota de 21 agentes, controle de acesso, homologação temporária, revogação e ausência de autorização para negociar.
- Teste `ProductionRiskPolicyHttpHomologationTests` aprovado: 2/2. Corrigido o caminho dos binários para o layout de compilação isolada (commit `c2b9497`).
- Ambiente Docker recuperado após interrupção temporária do Docker Desktop: 9 containers em execução; Web, API e SQL Server saudáveis.
- Verificação HTTP após recuperação: `/api/health` 200; `/api/admin/agents/activity` anônimo 401; Prometheus, Grafana e Alertmanager 200.
- Relatórios temporários de teste preservados no computador e ignorados pelo Git (commit `202644f`).

## Limitações e pendências

- O teste de 21 agentes valida o comportamento da API **isolada**; não demonstra que os 21 executores estejam ativos no ambiente Docker.
- A regressão antiga utilizava binários anteriores à correção de caminho e mostrou a falha esperada de descoberta do RAC.Web.dll. Uma regressão sequencial dos binários corrigidos foi preparada para começar após o término da anterior. Somente seu resultado final pode liberar a homologação.
- A sessão atual não possui `RAC_ISOLATED_SQL_PASSWORD` e não há arquivo `.env` no repositório; `docker compose config` falha sem essa variável. Não modificar senha, banco ou deployment sem recuperar o procedimento seguro de implantação.
- A origem da interrupção do Docker Desktop não foi diagnosticada.
- Não realizar negociação real, ativar Binance real, alterar chaves ou desligar proteções de risco.

## Critérios de conclusão

1. Regressão completa corrigida aprovada ou falhas remanescentes investigadas.
2. Deploy controlado no compose isolado usando a configuração de segredo já existente, sem expor a credencial.
3. Verificação autenticada do estado efetivo dos 21 heartbeats no dashboard administrativo.
4. Conferência da operação PAPER e recuperação após restart, sem ordens financeiras reais.
