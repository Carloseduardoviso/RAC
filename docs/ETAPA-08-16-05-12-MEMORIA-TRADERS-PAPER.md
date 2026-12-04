# RAC — 08.16.05.12 Integração das memórias dos traders PAPER

## Implementação

- A organização já contém os 12 membros `market-{ativo}` com função `PAPER_TRADING` e reporte a Ana. O motor PAPER é um serviço único; não foram criados serviços de trading adicionais.
- O adaptador `RacPaperTraderMemoryAccess` vincula `BTCUSDT`, `ETHUSDT`, `SOLUSDT`, `BNBUSDT`, `XRPUSDT`, `ADAUSDT`, `DOGEUSDT`, `AVAXUSDT`, `LINKUSDT`, `LTCUSDT`, `DOTUSDT` e `TRXUSDT` exclusivamente aos respectivos membros `market-*`. A matriz é validada contra o registro oficial.
- O acesso aceita uma instância de execução concreta como capacidade local e somente um símbolo suportado, nunca um ID de membro fornecido pelo solicitante.
- A leitura individual é transacional e somente de metadados de mensagens e tarefas da própria identidade; exige `ACTIVE` e função exata `PAPER_TRADING`. Não expõe conteúdo ou histórico de outros agentes.
- Quando `Paper:IndividualMemoryEnabled=true`, o serviço percorre os 12 traders antes de consultar preços públicos ou executar decisões PAPER. Qualquer falha interrompe o ciclo (fail-closed), sem abrir novas posições ou publicar ordens. Inicialização da conta PAPER continua com o comportamento original.
- A chave é **false por padrão**, nenhuma flag ou membro será ativado automaticamente. O recurso não altera estratégias, parâmetros de risco ou sinais: nesta etapa a memória é consultada como controle de identidade/isolamento, não como fonte de novas decisões.
- Conta virtual PAPER continua pausada após reinicialização; não existe acesso de pedidos à Binance real e a Testnet continua separada. Sem alterações de esquema ou novos endpoints.

## Homologação automatizada
- `RacPaperTraderMemorySqlTests`: dados de 12 traders separados e memória de terceiros, consulta isolada dos 12 símbolos, estado registrado e pausado recusado, função incorreta recusada, identidade de instância exigida, símbolo inválido recusado, recuperação em nova instância, zero ordens reais/Testnet no SQL descartável.
- `RacPaperTraderMemoryCycleSqlTests`: com a conta PAPER ligada **somente em banco descartável**, memória ligada e trader `REGISTERED`, a execução falha antes de qualquer chamada HTTP e de gravação de fill, posição ou auditoria de decisão; após criar outra instância o motor restaura a conta pausada.
- Casos existentes `PaperLockedRecoveryIsolationTests` e `PaperSqlRecoveryIntegrationTests` aprovados juntamente com os testes de isolamento.
- Testes de integração realizados em bancos SQL LocalDB temporários; não houve ativação no banco operacional.

## Publicação
- Testes direcionados: 4 aprovados no grupo PAPER existente e 2 aprovados na integração específica, sem falhas.
- Regressão completa: **880 aprovados, 0 falhas, 6 ignorados; total 886**, execução bem-sucedida.
- Git de implementação: commit `29e4b9d`, push para `main` confirmado.
- Release Docker da API compilado com sucesso; imagem anterior preservada em `rac-isolated-api:pre-paper-memory-20261203`. Somente `rac-isolated-api-1` recriado, sem reiniciar o SQL ou os demais contêineres.
- Nove contêineres em execução; API/Web/SQL saudáveis; `https://localhost:15443/api/health` respondeu HTTP 200.
- Ambiente: `Paper__IndividualMemoryEnabled` não definido no contêiner, portanto padrão `false`; não foram alteradas configurações de habilitação ou funções.
- SQL operacional consultado somente para leitura: 12 traders `REGISTERED`, zero credenciais não revogadas, 4 ordens históricas, zero TestnetOrders, Testnet desativada, carteira PAPER `Running=0`, `RiskLocked=0`.
- A operação real com memória ativada permanece pendente de homologação controlada; os testes em banco descartável não são equivalentes a uma execução operacional autenticada.
