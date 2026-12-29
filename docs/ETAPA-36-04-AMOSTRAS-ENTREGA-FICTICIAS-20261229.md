# 36.04 - Comparacao declarativa de amostras ficticias de entrega

Base: 9f0c288. Requisito: justificar streaming/feature store por carga e medicao.

- Amostras DEMO- pareadas possuem contagem comum de registros e tempos declarados de lote e fluxo, em milissegundos.
- Calcula totais separados, media ponderada por quantidade de registros, contagens de empate e duracao maior em cada modalidade; nao seleciona tecnologia.
- Rejeita amostras duplicadas, rotulos nao ficticios, duracoes nao positivas ou acima de um dia, contagem fora de limites e mais de 100 amostras.

## Evidencia
RED CS0234, tipo inexistente, exit 1. GREEN 17/17 testes aprovados em Release (5 novos, 12 regressoes do lote sintetico), zero falhas ou ignorados; GREEN_EXIT=0.

## Limite
Aritmetica sobre dados ficticios, nao benchmark real. Sem transporte, outbox, despacho, replay, feature store, acesso a fila ou runtime. Medicao real de carga, integracao e justificativa independente permanecem pendentes.
