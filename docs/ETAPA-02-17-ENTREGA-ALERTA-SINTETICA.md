# Etapa 02.17 - Ensaio isolado de entrega de alerta

Data: 2026-12-22. Incremento tecnico complementar. Nao e homologacao de destino externo real.

- tools/Invoke-RacAlertmanagerDeliveryIsolation.ps1 cria rede Docker interna exclusiva com nomes e labels GUID e dois containers descartaveis, sem portas publicadas; usa somente imagens ja locais prom/alertmanager:v0.28.1 e caddy:2-alpine com --pull never. Limites de CPU/RAM, tmpfs /alertmanager, nenhum volume persistente. Nao usa configuracao operacional, credencial, SMTP, servico RAC, dados financeiros ou rede externa.
- Receptor BusyBox nc exclusivamente na rede interna, aceita corpo JSON de POST /synthetic limitado a 64 KiB, captura bytes e devolve HTTP 200. Alerta ficticio RacServiceUnavailable com marcador GUID e severidade critical encaminhado pelo Alertmanager real; warning nao correspondente encaminhado ao receptor de descarte. Verifica no JSON efetivamente recebido status firing e resolved, identidade e severidade, e ausencia de warning.
- tools/Test-RacAlertmanagerDeliverySynthetic.ps1 exige -Execute explicitamente, verifica as evidencias retornadas e impede sucesso quando qualquer gate falha. Runner verifica rede interna, ausencia de portas e volumes persistentes, e so remove containers/rede com label de sua execucao; arquivos temporarios deletados e ausencia dos recursos confirmada. Resultado OperationalHomologation sempre false.

## Evidencias

- RED inicial: stage02-alert-delivery-red-20261222.log, runner inexistente, exit 1. Primeira integracao encontrou incompatibilidade do quoting do printf no PowerShell Windows nativo (JSON primitivo n); reproduzida em container sem rede, corrigida com echo. Reteste 3136, exit 0, dois webhooks.
- Revisao adicional detectou declaracao VOLUME padrao na imagem Alertmanager. Dois volumes anonimos dos ensaios anteriores foram individualmente identificados pelas correlacoes de eventos Docker mount/ID de container com label da execucao e timestamps, sem consumidores; removidos apenas esses dois (processo 12440), ausencia confirmada. Nao foram removidos volumes preexistentes nem feito prune.
- RED de armazenamento: stage02-alert-storage-red-20261222.log, processo 32980, assert de volume persistente rejeitou container, exit 1; limpeza do descartavel com rm -v.
- GREEN final: stage02-alert-storage-green-20261222.log, processo 21512, 41,91 s, exit 0. SYNTHETIC_ALERT_DELIVERY_OK: Scope SYNTHETIC_INTERNAL_ONLY; FiringDelivered=true; ResolvedDelivered=true; UnrelatedAlertDiscarded=true; CleanupVerified=true; WebhookCount=2; OperationalHomologation=false.
- Processo 11332: EXECUTION_GUARD_OK (sem -Execute rejeitado); eventos Docker do ensaio final confirmaram dois containers proprios e 0 montagens de volume persistente; FINAL_NO_VOLUME_MOUNTS_OK. Reconsulta sem containers/rede com label do ensaio.
- Reproduzir apenas em ambiente com as duas imagens previamente presentes: powershell.exe -NoProfile -NonInteractive -File tools/Test-RacAlertmanagerDeliverySynthetic.ps1 -Execute. Nenhuma imagem baixada.

## Limites

A prova valida fluxo de notificacao do Alertmanager para webhook ficticio em rede interna, nao SMTP/TLS de terceiro, entrega a operador, disponibilidade de Prometheus operacional, fallback real ou SLA externo. Nao modifica alertmanager.yml, Compose ou receptor existente. A configuracao operacional de destinatario real, envio e confirmacao por operador continuam sujeitos a autorizacao separada. Etapa 02.17 permanece com homologacoes externas e aceite formal pendentes.
