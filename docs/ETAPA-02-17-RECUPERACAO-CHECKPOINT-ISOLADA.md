# Etapa 02.17 - Ensaio isolado de objetivos de recuperacao por checkpoint

Data: 2026-12-22. Base 53acb75. Ambiente: exclusivamente SQL Server LocalDB descartavel, worktree Stage02, sem conexoes ao RAC_Isolated, APIs externas ou credenciais operacionais.

## Incremento tecnico

- RacRecoveryObjectiveAssessment calcula idade do checkpoint recuperado no instante do incidente simulado, duracao da recuperacao e diferenca entre o ultimo tick confirmado e o tick recuperado; timestamp do arquivo de backup nao e usado como RPO.
- Objetivos RPO/RTO positivos, ordem temporal e dos ticks consistentes, SHA-256 valido e duracao positiva exigidos. Hash divergente, integridade SQL nao comprovada, motor nao pausado, perda de bloqueio de risco ou ordens financeiras impedem resultado aprovado. Resultado explicitamente isolado, OperationalHomologation sempre false.
- Novo teste integrado: em banco sintetico registra checkpoint tick 17 com bloqueio de risco; BACKUP COPY_ONLY CHECKSUM; atualiza checkpoint da fonte para tick 20; registra instante do incidente simulado; RESTORE VERIFYONLY CHECKSUM, RESTORE em banco distinto e DBCC CHECKDB. Recria duas vezes RacPersistentEngine sobre a copia, verifica pausa, risco bloqueado, recusas START/RESET, estado JSON exato e hash, zero Orders/TestnetOrders. Fonte permanece tick 20. Limpeza dos dois bancos confirmada por DB_ID NULL e exclusao da pasta temporaria.
- Objetivos de ensaio (nao SLA contratado): RPO 24h e RTO 60min, conforme alvos propostos em ETAPA-02-17-HOMOLOGACAO-SEGURANCA.md.

## Evidencia reproduzida

- RED: stage02-objectives-red-20261222.log, CS0246 esperado (classe ainda inexistente), exit 1.
- GREEN Release, dotnet test -m:2, processos 13040 e log stage02-objectives-green-20261222.log: 24 aprovados, 0 falhas, 0 ignorados; 47,3292 s suite, exit 0. Inclui 13 casos unitarios de limites e falhas de integridade/seguranca, teste novo SQL e dez regressoes de recuperacao existentes.
- Nova prova LocalDB executada 35 s: checkpoint recuperado 17, ultimo confirmado 20, perda deliberada simulada de 3 ticks; idade do checkpoint 0,688 s; janela de recuperacao medida por Stopwatch 9,279 s (VERIFYONLY, RESTORE, DBCC, recriacao do motor, verificacoes). Hash do JSON sintetico recuperado 7383330BA1EB8F65FB4900B7E4E716D0A9FCC313BC82C935B457DC31F1E27837; ISOLATED_CHECKPOINT_RECOVERY_OK e ISOLATED_SQL_AND_FILES_CLEANUP_OK.
- Nenhum backup operacional, container, agendador, certificado, credencial, volume, migration operacional, configuracao de risco, ordem ou ambiente implantado alterado.

## Limites e pendencias

Este resultado prova apenas recuperacao SQL + instancia do motor em ensaio no mesmo host e evidencia de perda do checkpoint. Nao prova RPO real apos incidente, RTO integral de API/Web/Worker, indisponibilidade do host, restauracao offsite ou recuperacao de chaves em host independente. Nao substitui o disparo natural do agendador, entrega externa de alertas, sessao autenticada apos cutover/restart, troca/rotacao operacional de certificados, aceite humano formal ou auditoria global. A etapa 02.17 permanece aberta para essas homologacoes e eventuais pendencias de revisao concorrente; nenhuma ordem ou implantacao autorizada.
