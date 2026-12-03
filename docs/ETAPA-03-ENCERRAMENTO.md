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
