# RAC — Etapa 08.16.05.17.03 — Heartbeat dos três líderes

## Escopo
Integração do monitor process-local `RacAgentHeartbeatMonitor` (etapa 08.16.05.17.02)
com execuções reais de Ana, Rebeca e Carlos, sem habilitar agentes, ordens, testnet ou negociações.

- **Ana**: o worker de aconselhamento registra RUNNING no início de cada ciclo,
  IDLE após retorno normal, FAILED com apenas o tipo da exceção em falha,
  STOPPED na saída/cancelamento. Worker permanece sujeito ao opt-in existente
  `Specialists:AnaAdvisory:Enabled` (false por padrão).
- **Rebeca**: somente o POST autorizado
  `/api/ana/rebeca/market-review`, após validar o par de tarefas,
  registra ciclo ao invocar efetivamente `ReviewAndPublishAsync`.
  Não transforma os feeds de notícias em sinal de presença do agente.
- **Carlos**: o batch opcional de pedidos de revisão registra cada tentativa
  de publicação efetivamente despachada a `CarlosReviewRequestPublisher.PublishAsync`;
  nenhuma observação é criada se não existir pedido pendente. O batch segue
  condicionado ao opt-in `Specialists:AnaAdvisory:CarlosBatchEnabled`
  dentro do advisory habilitado.

## Segurança e interpretação
O monitor é singleton na API, mantém apenas metadados em memória, não persiste
segredos nem textos de evidências, não altera OrganizationMembers e retorna
`TradingAuthorized=false`. Início/conclusão não significam autenticação por
credenciais individuais. Ausência de execução aparece como NOT_OBSERVED;
falha aparece como FAILED; cancelamento como STOPPED; execuções com última
observação desatualizada passam a STALE. A cada reinício da API os sinais
anteriores desaparecem e não são reconstruídos artificialmente.

Essa etapa **não** publica heartbeats no painel ou Grafana e não habilita
qualquer flag de execução. Uma leitura operacional em tempo real exige a etapa
de exposição segura e os próximos workers específicos. Rebeca e Carlos não têm
um processo contínuo independente de advisory nesta integração.

## Validação
Testes de ciclo de Ana; isolamento Rebeca/Carlos; sucesso, falha e
cancelamento sem vazamento do texto da exceção; contratos de DI e testes
de revisão coletiva com SQL descartável. Nenhuma ordem ou testnet é enviada
pelos novos métodos de instrumentação.

Validação em 04/12/2026 no computador 080001325ADPLAN:
- Testes direcionados: 25 aprovados, 0 falhas.
- Regressão geral: 893 aprovados, 0 falhas, 6 ignorados (899 no total).
