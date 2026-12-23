# Etapa 13.17–19 / 13.22 — observacao local e reconciliacao de metricas

Baseline edf488f. O gateway ja emite cinco instrumentos BCL com etiquetas finitas, mas nao havia consumidor de producao isolado. Este incremento introduz RacLocalGatewayObservation, listener explicitamente instanciado e descartado, sem registro automatico, dependencia, endpoint, exportador conectado, persistencia, rede ou alteracao do gateway.

## Escopo e seguranca

- Somente nome/versao do Meter RAC.LocalOllamaGateway/1.0, nomes/tipos/unidades dos cinco instrumentos existentes e etiquetas exatas protocol/outcome: no maximo 2x10 linhas. Nenhum prompt, modelo, agente, endpoint, digest, identificador ou mensagem de erro coletado.
- Publicador duplicado ou contrato desconhecido invalida observacao; identidade de origem NAO e atestada por nome/versao. Valores invalidos, etiquetas extras/duplicadas, amostras ou duracao acima de limites locais e tokens em falhas fecham a exportacao. Contador de chamadas exige incremento 1, tokens externos exige valor 0.
- Captura concorrente com agregados limitados (um bilhao de amostras por instrumento/linha, duracao de ate 24h por amostra, ate 1 milhao de tokens por medicao). Snapshots imutaveis. Sem registro por chamada nem armazenamento sem limite. In-flight ou lacuna de medicao retorna INCOMPLETE_AGGREGATE (contagens divergentes) e nao gera texto. Contagens reconciliadas demonstram apenas consistencia agregada, nao correlacao por chamada, autenticacao, faturamento ou completude da coleta.
- Prometheus text local, deterministico, no maximo 120 linhas, numeros invariantes de cultura, etiquetas literais, somente quando aggregate reconciliado. Exportador/scrape/dashboard nao registrados. External zero sample count significa observacao de contrato, nao medicao de egress ou faturamento.
- Razoes fechadas distinguem contrato invalido, valor/etiqueta invalido, divergencia de contagens e falha do gateway observada. Sem alerta financeiro, mudanca de risco ou acao. SourceAuthenticated, ExternalEgressAttested, ExecutionAuthorized e TradingAuthorized sempre false; ObservedMonetaryCost sempre null.
- Stage17 RacOperationalResourcePolicy e Stage22 RacCorporateCostAttribution permanecem responsaveis por limites/reconciliacao declarados; nenhum custo, GPU, CPU, energia ou reserva foi inferido de tokens. Nao substitui explicabilidade de pareceres individuais/uncertainty, anomalias de mercado, captura operacional autenticada, hardware/custos medidos ou Grafana/Prometheus/Loki/Tempo/OpenTelemetry integrados. Subetapas 13.17–19/22 continuam parciais; nenhuma ativacao ou homologacao integral.

## Evidencia

- RED PID35984: CPU49/27 RAM10206700/10184248 KiB, restore apenas cache local, Release -m:2. Exit1 CS0246 tipo RacLocalGatewayObservation inexistente no novo teste; log stage13-observation-red.log.
- GREEN PID14652: CPU59/33 RAM10468352/10479548 KiB, Release -m:2, 123/123 aprovados, zero falhas/ignorados, suite 3s, total39,70s, exit0. 10 casos novos (observacao real do Meter BCL existente com dados sinteticos, no data, status inesperado, par de tokens ausente, duracao invalida, instrumento estranho/duplicado, concorrencia e descarte) e regressoes gateway/advisory/HTTP/arquitetura/custo/capacidade. Log stage13-observation-green.log.
- Dois avisos anteriores CS8620 (UniversityFormationDemand) e xUnit2031 (InstrumentCatalogArchive). Nenhum aviso novo, chamada real de modelo, token externo, ordem, SQL, deploy ou mudanca de politica.
