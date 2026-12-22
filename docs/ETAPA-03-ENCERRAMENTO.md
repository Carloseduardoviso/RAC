# Etapa 03 - Encerramento tecnico

Data: 2026-12-01. Escopo: controle de requisicoes publicas, sem autorizacao de negociacao.

- Gate e orcamento compartilhados entre api.binance.com e data-api.binance.vision; Testnet isolada.
- Seis clientes publicos integrados; novos endpoints de precos, candles, ping e filtros.
- Orcamento interno de 1200 por minuto, intervalo minimo de 2 segundos, bloqueio 418/429 e Retry-After.
- Teste simulado de cinco clientes concorrentes: somente uma requisicao chega ao transporte durante bloqueio simulado.
- Oito testes especificos aprovados; regressao definitiva: 634 aprovados, zero falhas, zero ignorados (82 segundos).
- Pesos internos: time/ping 1, ticker/price 4, klines 2, exchangeInfo 20, ticker/24hr 80, depth 250.

## Limites e pendencias operacionais

Pesos sao estimativas internas, nao certificacao dos limites oficiais. Controle local ao processo; nao garante coordenacao entre instancias. Testes simulados nao comprovam disponibilidade, carga sustentada ou ausencia de disputa entre clientes em producao. Homologacao operacional, validacao de pesos oficiais e observabilidade sob carga permanecem pendentes. Nenhuma ordem enviada, nenhuma migracao operacional ou liberacao de risco realizada. Alteracoes independentes da etapa 08 permanecem fora deste commit.

## Etapa 03.14 - Validacao dos limites oficiais (2026-12-02)

Validacao registrada em `docs/ETAPA-03-14-LIMITES-OFICIAIS.md`. Consulta real a `GET /api/v3/exchangeInfo` retornou REQUEST_WEIGHT 6000/min, ORDERS 100/10s e 200000/dia, RAW_REQUESTS 300000/5min. O RAC conserva teto interno de 1200 pesos/min (20% do limite observado), pesos de endpoint documentados e backoff para 429/418. A protecao permanece process-local; nao equivale a coordenacao global entre multiplas instancias. Os limites podem mudar e devem ser revalidados; nenhuma ordem foi enviada.

## Encerramento tecnico da Etapa 03 - 2026-12-22

Escopo: integracao publica e protecao de requisicoes, em simulacao local, sem ordens. As 16 subetapas do checklist historico de 03/12/2026 foram reconciliadas; 03.01-03.13 ja tinham evidencias anteriores de implementacao.

- 03.14 - Limites oficiais revalidados por uma consulta GET publica a exchangeInfo: REQUEST_WEIGHT 6000/min, ORDERS 100/10s e 200000/dia, RAW_REQUESTS 300000/5min. O limite RAC permanece 1200 pesos/min, sem alteracao. Pesos internos nao sao garantias da Binance.
- 03.15 - Homologacao TECNICA em carga sintetica: RacPublicSustainedLoadTests revalidou 30 minutos simulados, 900 janelas e 12 clientes (10800 tentativas); novo teste de 60 minutos, 1800 janelas e 12 clientes (21600 tentativas), com pesos mistos 1/2/4/20/80/250, bloqueios esperados, aliases compartilhados e orcamento rolante nunca acima de 1200. Testnet permanece independente. Regressao Release: 11 aprovados, zero falhas ou ignorados. Sem trafego de carga externo.
- 03.16 - Monitoramento efetivo no ambiente local isolado: Prometheus e Blackbox ativos, dois alvos publicos coletados a cada 30s, 60 amostras brutas por alvo em 30 minutos, 120/120 respostas HTTP 200, sem lacunas maiores que 30,004 s. Media ping 0,571s; media consulta publica 1,497s; pico 2,802s. Regra de latencia esteve pending em uma consulta e retornou inactive depois; tres regras Binance saudaveis. Promtool aprovou dez regras; Alertmanager respondeu HTTP 200 no endpoint de prontidao (nenhuma notificacao externa disparada).
- Novo verificador tools/Test-RacStage03Monitoring.ps1 consulta somente as APIs locais Prometheus/Alertmanager, confirma janela de amostras, gaps, status e saude das regras. Execucao positiva exit 0 (RAC_STAGE03_MONITORING_OK); negativa com porta local indisponivel exit 2; sintaxe aprovada.
- Checklist tecnico da simulacao: 16/16. A Etapa 03 fica tecnicamente encerrada no ambiente local. Nao confundir carga sintetica com carga sustentada real de producao, nem declarar coordenacao global de IP entre multiplas instancias, garantia de disponibilidade ou homologacao financeira. O limite e process-local; integracoes distribuidas exigem futura coordenacao compartilhada, caso sejam autorizadas. Sem deployment, ordens, migrations operacionais ou alteracao dos limites.

Proximo desenvolvimento: Etapa 04, iniciar pela 04.08 (realizacao de lucro em PAPER) e 04.15 (avaliacao de rentabilidade liquida), preservando os gates independentes. Aprovacao e operacao sustentada de estrategias dependem de evidencia, sem ativacao financeira.
