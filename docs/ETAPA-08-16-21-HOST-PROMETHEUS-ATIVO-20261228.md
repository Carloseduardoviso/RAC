# 08.16.21 - Telemetria fisica no Prometheus Linux ativo

Data: 2026-12-28. Base isolada 48998fb, ainda sem publicacao na main.
Integracao de monitoramento autorizada; nenhuma mudanca de controle,
fila, orcamento, permissao, banco ou containers ativos.

## Implementacao
RacHostPrometheusDocument converte documento limitado e fresco V1
em exposicao agregada de CPU, RAM e armazenamento fisico Windows.
Usa cultura invariante, preserva metrica indisponivel por flag, nao
publica zero falso e omite o valor desconhecido. CLI manual
prometheus le stdin com o mesmo limite/validacao. Publicador dedicado
Publish-RacHostTelemetry.ps1 coleta e grava atomicamente rac-host.prom.
O coletor anterior de containers permanece inalterado. Origem nao
autenticada; dados informativos, nao autoridade de capacidade.

## Evidencias
- RED CS0103 por formatter ausente, exit 1.
- GREEN Release **74/74** (3 novos, inclui 71 anteriores), exit 0,
  zero falhas/ignorados; cinco avisos preexistentes. Suite integral
  global nao reexecutada.
- Publish CLI exit 0. Duas escritas em diretorio ficticio e substituicao
  atomica com backup confirmadas.
- Copia do artefato e script dedicados conferida por SHA256.
  DLL 785CB8F75542E8D1DC92FE1FFC09AD3BA34B9FB95228FDB0B022D76F7C570384,
  script B8B8D18A061254FA7DD75861483985C9366020BC0AD3BECF952BC18EABC21007.
- Arquivo novo rac-host.prom publicado no diretorio ja montado read-only
  no node-exporter Linux. Tarefa dedicada RAC-Isolated-HostTelemetry,
  interativa, privilegio limitado, intervalo de 1min, sem sobreposicao.
  Dois ciclos, 10:07:51 e 10:08:50 UTC-04, resultado zero.
- Prometheus ativo retornou CPU 47,66%, RAM 62,49%, volume 53,45%,
  3 metricas presentes, idade 73 s (inclui scrape). Coletor de containers
  normal, idade 28 s, 9 containers; API HTTP 200. Nenhum reinicio.
- O monitor continua ligado; evita confundir percentuais por container
  com capacidade fisica do Windows.

## Limites
A telemetria de host esta integrada ao monitor ativo, nao ao
planejador operacional da API/worker. Fila real exige sessao
administrativa legitima; nenhum acesso contornado. Imagens em
execucao antigas, migration 63 nao aplicada operacionalmente.
Por diretriz do proprietario, deixar esses aceites pendentes e
prosseguir com outras subetapas. 08.16.21 permanece parcial.
