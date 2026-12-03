# Etapa 03.14 - Validacao dos limites oficiais da Binance Spot

Data da verificacao: 2026-12-02, aproximadamente 22:32 (-04), usando consulta publica direta a `GET https://api.binance.com/api/v3/exchangeInfo` no computador DESKTOP-MI73RHO.

## Limites retornados pelo endpoint oficial

| Tipo | Intervalo | Limite retornado |
|---|---:|---:|
| REQUEST_WEIGHT | 1 minuto | 6000 |
| ORDERS | 10 segundos | 100 |
| ORDERS | 1 dia | 200000 |
| RAW_REQUESTS | 5 minutos | 300000 |

A documentacao oficial informa que os limites sao por IP, que cada endpoint possui peso proprio, que o cabecalho `X-MBX-USED-WEIGHT-*` informa o consumo e que respostas 429 exigem backoff. Repetir requisicoes apos 429 pode provocar bloqueio 418; `Retry-After` informa o tempo de espera.

## Comparacao com a protecao interna RAC

- `RacPublicWeightBudget` usa capacidade interna de 1200 pesos por minuto, 20% do REQUEST_WEIGHT observado (margem conservadora de 80%). Nao representa o limite oficial da Binance.
- Pesos internos estimados: time/ping 1; ticker/price 4; klines 2; exchangeInfo 20; ticker/24hr 80; depth 250 (estimativa conservadora para o maior nivel de profundidade suportado pelo endpoint).
- `RacPublicRequestHandler` aplica intervalo minimo de 2 segundos e respeita `Retry-After` para 429/418, mantendo bloqueio fail-closed.
- `data-api.binance.vision` e normalizado para o mesmo gate de `api.binance.com`; Testnet permanece isolada.
- A consulta de `exchangeInfo` e uma fotografia validada nesta data; o limite interno 1200 nao e atualizado automaticamente quando a Binance altera os limites. Revalidar periodicamente antes de ampliar capacidade.

## Evidencias

- Consulta publica real de `exchangeInfo`: REQUEST_WEIGHT=6000/MINUTE; ORDERS=100/10 SECOND e 200000/DAY; RAW_REQUESTS=300000/5 MINUTE.
- Revisao do codigo confirmou limite interno 1200/min e estimativas por endpoint descritas acima.
- Testes focados executados em 2026-12-02: 21 aprovados, 0 falhas, 0 ignorados, incluindo RacPublicWeightBudgetTests, RacPublicRequestGateTests, RacPublicRequestHandlerTests e RacPublicRequestConcurrencyTests.

## Limites e ressalvas

- O controle e local ao processo. A Binance contabiliza por IP; varias instancias/processos no mesmo IP exigem coordenacao externa compartilhada para garantir um teto global. Nao declarar protecao multicontainer/global com a implementacao atual.
- A validacao cobre os limites publicos consultados e a protecao de requisicoes publicas. Nao valida limites de ordens em producao, pois nenhuma ordem foi enviada e a operacao financeira continua desabilitada.
- O valor oficial pode mudar; o RAC deve continuar conservador e consultar/revalidar `exchangeInfo` antes de qualquer aumento do orcamento interno.

## Fontes oficiais

- https://developers.binance.info/en/docs/products/spot/rest-api
- https://api.binance.com/api/v3/exchangeInfo
