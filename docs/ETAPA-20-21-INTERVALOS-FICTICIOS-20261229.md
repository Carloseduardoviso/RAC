# 20.21 - Resumo retrospectivo de intervalos ficticios de crise

Base: 8ec527d. Incremento matematico isolado sobre intervalos declarados, sem gerar falhas.

- Intervalos DEMO- em segundos relativos; inicio inclusivo, fim exclusivo, meta de duracao declarada. Maximo 100 eventos dentro de um dia ficticio.
- Calcula duracao da uniao, duracao simultanea de dois ou mais eventos, pico de simultaneidade e contagem de metas excedidas. Nao soma pares sobrepostos nem trata eventos adjacentes como simultaneos.
- Rejeita duplicatas, rotulos nao ficticios, intervalos incoerentes e metas fora de limites. Nenhum identificador, host, dependencia ou dado operacional no resultado.

## Evidencia
RED CS0234, tipo inexistente, exit 1. GREEN 18/18 aprovados em Release (5 novos, 13 regressoes RPO/RTO documentais), zero falhas ou ignorados; GREEN_EXIT=0.

## Limite
Evidencia parcial de aritmetica sobre eventos ficticios; sem simulacao em runtime, falhas causadas, causalidade, reconciliacao integrada, historico real, failover, acao ou ordem. Continuidade e recuperacao ponta a ponta pendentes.
