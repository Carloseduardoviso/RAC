# 10.25 - Matriz de ensaios isolados e limites de homologacao

Data: 2026-12-28. Base publicada 07e6eb3.

## Evidencias reexecutadas
- 13/13 .NET Release: PaperLiquidityEvidenceTests,
  PaperLiquidityStressAuditTests, LiquidityConstrainedBacktestTests.
  Zero falhas/ignorados; cinco avisos preexistentes na compilacao.
- 11/11 Node: broker-comparison-sample.test.cjs,
  broker-comparison-preview.test.cjs e broker-admin.test.cjs.
  Zero falhas/ignorados, DOM e contrato HTML.
- 24 testes distintos neste lote, exit 0 nas duas suites.
  Recorte direcionado, nao suite integral. Restauracao de pacotes
  exclusivamente do cache local, sem operacoes de rede financeira.

## Matriz por criterio original 10.25

| Criterio | Evidencia delimitada | Estado integral |
|---|---|---|
| Compra | Proxy de custo e volume sintetico, sem ordem | Pendente |
| Venda | Proxy de custo de ida e volta, sem ordem | Pendente |
| Empate | Nenhum roteador ou criterio implementado neste lote | Pendente |
| Saldo insuficiente | Nenhuma conta ou saldo consultado | Pendente |
| Taxas | Estimativa hipotetica e ausencia de custo preservada | Pendente |
| Cotacao vencida | Campo declarativo de idade, sem fonte real | Pendente |
| Falhas | Entrada invalida e dados ausentes nao fabricam evidencia | Pendente |
| Preenchimento parcial | Fixture de volume parcial, nao fill de corretora | Pendente |
| Concorrencia | Nenhuma execucao concorrente de ordens ensaiada | Pendente |
| Isolamento | Testes puros e DOM, sem SQL operacional ou provedor | Pendente |
| Regressao | Recorte 24/24 aprovado, suite integral nao executada | Pendente |

## Limites
A matriz nao declara SOR homologado: o recorte comprova somente
componentes consultivos e simulacao de dados. Permanecem pendentes
10.23, comparador multicorretoras integral, AC06, ambiente PAPER
operacional e sandbox/Testnet. Nenhum checkbox alterado.
- Nenhuma ordem, chamada de corretora, credencial, saldo real,
  migration operacional, ativacao ou deploy executados.