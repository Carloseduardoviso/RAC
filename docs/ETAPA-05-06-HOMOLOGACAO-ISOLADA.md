# Homologacao isolada das etapas 05 e 06 - 2026-12-22

Host DESKTOP-MI73RHO, branch main; Carlos autorizou expressamente ensaios com saldo ficticio na Binance Spot Testnet e especialistas isolados. Nenhuma habilitacao operacional de negociacao, ordem real, deploy ou migration operacional. Testes de ordens foram executados apenas pela suite de contrato manual, nao pelo executor operacional. A trava de codigo TestnetExecutionPolicy.SubmissionExplicitlyAllowed permanece false.

## 05.14 - contrato externo Testnet verificado

- Diagnostico read-only: credencial Testnet protegida configurada, autenticacao valida, 12/12 pares com MARKET, zero falhas e zero ordens; exit 0.
- Protecao adicionada em RacStage05SandboxLiveTests: destino fixo Testnet HTTPS, sem redirects, somente IDs da execucao, uma mutacao por ID, rejeicao de host real e cancel-all. Testes Debug do guard, MVP 1.2.1 e readiness: 28/28, exit 0.
- Ensaio manual opt-in f4a833a0bc2b4be1: MARKET BUY e MARKET SELL BTCUSDT com saldo ficticio confirmados FILLED por consultas assinadas; uma LIMIT_MAKER propria cancelada, status CANCELED e zero quantidade executada nessa ordem. Limite de notional planejado por ordem: 20 USDT ficticios. Sem repeticao de POST e sem ordens reais. Teste 1/1 aprovado, EXIT 0.
- Logs: %LOCALAPPDATA%/RAC-Viso-Audit/stage05-testnet-readonly-20261222.log, stage05-sandbox-guard-debug-20261222.log, stage05-sandbox-f4a833a0bc2b4be1.log.

## 05.15 e 05.16 - pendentes

A verificacao sustentada read-only da mesma execucao iniciou as 14:47 UTC, com 31 amostras por 30 minutos, sem novas mutacoes, primeira amostra aprovada. Resultado final ainda nao observado. Esta verificacao nao aprova operacao continua de ordens pelo executor operacional. 05.16 requer aprovacao final do coordenador apos evidencias.
Checklist 05: 14/16 no escopo de contrato externo isolado. Ordem operacional/Testnet do executor permanece bloqueada.

## 06.19 - homologacao da execucao operacional dos seis especialistas no RAC isolado

- Seis testes focados aprovados, exit 0, 20,44 s (Daniel: descoberta publica com 20 candidatos; Gabriel: matriz historica existente; Samuel: profundidade publica; Lucas: sondas publicas/Testnet; Rafael e Miguel: testes com carteira ficticia bloqueada em LocalDB descartavel).
- Em execucao no RAC_Isolated, API e SQL saudaveis; configuracao dos seis especialistas habilitada no container existente, sem alteracao. Health SIMULACAO_LOCAL com realOrdersEnabled=false e testnetOrderEnabled=false.
- Consulta SELECT agregada em 14:43 UTC contra RAC_Isolated, ultimos 75 minutos: todos os especialistas com tarefa concluida e parecer de mesma correlacao. Logs API confirmaram as mesmas quantidades:

| Especialista | Tarefas concluidas | Pareceres correlacionados |
| --- | ---: | ---: |
| Daniel | 1 | 1 |
| Gabriel | 1 | 1 |
| Rafael | 78 | 78 |
| Samuel | 79 | 79 |
| Miguel | 74 | 74 |
| Lucas | 149 | 149 |
| Total | 382 | 382 |

- SQL: TestnetOrders=0 no banco operacional isolado. O ensaio de contrato externo da 05 usa somente o sandbox separado, nao gera ordens nesse banco.
- Logs dos ultimos 75 minutos nao mostraram falhas de ciclo dos seis especialistas na filtragem especifica; houve registro historico isolado de falha Samuel em 05/12, sem falhas nos resultados recentes.
- Nao se presume homologacao de negociacao, credenciais individuais de todos os 21 agentes ou sessao autenticada de painel. Sao requisitos distintos de etapas posteriores. 06.19 comprovada para a operacao isolada autorizada; checklist historico 06: 19/19 nesse escopo, sem ativacao real.

## Etapa 07

RacStage07PublicScaleLiveTests iniciou ensaio de 20 ativos e seis meses de arquivos publicos com SHA256. Nao declarar 07.18 completa antes de 120 arquivos, 2880 resultados mensais e exit 0. 07.19 exige candidato elegivel e janela prospectiva independente encerrada; V2 vai de 01/01 a 01/07/2027. Ausencia de candidato nos resultados historicos nao prova rentabilidade. 07.20 requer ativacao operacional autorizada, separada de pesquisa e sem negociacao.
