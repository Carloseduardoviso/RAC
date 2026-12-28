# 08.16.21 - Verificacao do monitor em execucao

Data: 2026-12-28. Main e270fc0. Ensaio somente leitura inicial e
reativacao controlada do coletor de monitoramento, autorizada pelo
proprietario. Nenhuma alteracao na fila, no orcamento ou nos containers.

## Evidencias operacionais
- Docker: 9 containers RAC isolados em execucao; API/Web/SQL saudaveis.
  API/Web usam 9792436 (26/12), anterior a main e270fc0.
  GET /api/health HTTP 200. A consulta administrativa da fila sem sessao
  legitima retornou 401; nenhum dado operacional da fila foi lido.
- Prometheus saudavel, mas metricas de container estavam congeladas:
  timestamp de 06/12 06:17:37 UTC, confirmado no arquivo e Prometheus.
  Tarefa existente RAC-Isolated-ContainerMetrics estava desativada,
  ultimo resultado 1. O diretorio explicitamente configurado na tarefa
  e montado em leitura no exporter corresponde a RAC-Isolated/metrics,
  nao ao diretorio default do script.
- Execucao pontual do coletor existente (-Once, diretorio correto):
  exit 0, 37 linhas de metricas e atualizacao 28/12 13:23:27 UTC.
  Exportacao da definicao da tarefa preservada antes da reativacao.
  Mantidos a mesma acao, usuario, privilegios e repeticao de 1 minuto.
- Execucao pela tarefa reativada 09:23:47 UTC-04, resultado 0,
  arquivo atualizado 13:23:51 UTC. Segunda execucao automatica
  09:24:33 UTC-04, resultado 0, arquivo 13:24:37 UTC.
  Prometheus confirmou idade 22,29 s, 9 containers running, 9 series
  CPU e 9 series memoria. API continuou HTTP 200; uptime dos 9
  containers preservado, sem reinicio.
- Os percentuais por container nao equivalem a utilizacao fisica
  do host. Nao substituem os dados GPU/VRAM ou quotas necessarios
  para capacidade operacional.

## Limites
Coletor de metricas operacionais restaurado. 08.16.21 continua parcial:
fila administrativa autenticada, integracao da versao atual ao runtime,
politica sob dados reais e aceite independente ainda nao homologados.
A tarefa reativada coleta metricas somente; nao inicia agentes,
altera fila, orcamento, migracoes ou operacoes financeiras.
