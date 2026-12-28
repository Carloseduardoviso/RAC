# Etapa 09 - Ensaio em tempo real e pre-condicoes operacionais

Data: 2026-12-28. Base 0643807, teste em worktree isolada.

## Verificacao somente leitura do ambiente ativo
- Containers API, Web e SQL saudaveis; API/Web ainda na imagem
  20261226-9792436. Nenhuma reinicializacao executada.
- RealOrdersEnabled=false e TestnetOrdersEnabled=false no ambiente.
- Specialists__AnaAdvisory__Enabled=true;
  PersistedCapitalReviewEnabled nao declarado explicitamente;
  ReviewRequestsEnabled=true e CarlosBatchEnabled=true.
- O perfil isolado da etapa 09 exige revisao persistida opt-in e
  ReviewRequests/CarlosBatch false. Nao alterar fluxos ativos sem
  backup/restauracao verificados, identificacao do banco e estado PAPER,
  evidencias recentes e janela de manutencao aprovada.
- Nao foram lidos saldos, credenciais, sessoes ou dados operacionais;
  configuracao de ambiente observada nao substitui validacao do ledger.

## Ensaio cronometrado isolado
A fixture RacAnaCapitalSustainedCycleSqlTests passa a exercitar
tambem TimeProvider.System, preservando o cenario virtual original.
Apenas bancos LocalDB GUID RAC_STAGE09_CAPITAL_, configuracao
consultiva e dados ficticios. Relogio real, tres ciclos do worker,
intervalo individual de 55-75 segundos e total de 110-150 segundos
entre primeiro e terceiro. Evidencias sinteticas preparam a expiracao.

- Release: **2/2 aprovados**, exit 0, cinco avisos preexistentes.
- Virtual: 3 ciclos, 120 segundos virtuais; wallclock: **120,01 segundos**
  entre primeiro e terceiro, 3 ciclos, janela de 15 minutos.
- Dois pareceres persistidos, zero duplicidades; evidencia Rafael
  expirada e Carlos futuro rejeitados, ledger inalterado.
- Asserts verificam zero ordens, TestnetOrders e tarefas na fixture.
- Limpeza LocalDB: 0 bancos de fixture restantes. Containers ativos
  continuaram saudaveis. Suite integral nao reexecutada.

## Aceite
O teste demonstra temporizacao real do worker e integridade da fixture,
nao ativacao nem observacao do servico operacional ativo.
Faltam backup/restauracao, verificacao do banco e dados operacionais,
janela controlada e aceite independente. Etapa 09 nao homologada
integralmente. Nenhuma ordem, credencial, migration operacional,
mudanca de flags ou deploy.