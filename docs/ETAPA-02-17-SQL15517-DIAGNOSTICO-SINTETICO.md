# Etapa 02.17 - diagnostico sintetico SQL15517

A copia SQL2022 real anterior restaurou com CHECKSUM e DBCC, mas parou no primeiro batch do upgrade com 15517, antes do marcador baseline. A origem exata permanece desconhecida. Esta prova local isolada visa distinguir duas classes, sem ler/copiar backup real nem SID operacional.

Referencias oficiais:
- https://learn.microsoft.com/en-us/sql/t-sql/statements/execute-as-transact-sql : usuario associado a login ausente nao pode ser representado.
- https://learn.microsoft.com/en-us/sql/relational-databases/errors-events/mssqlserver-15517-database-engine-error : contexto principal invalido, inclusive dbo apos restore.
- https://learn.microsoft.com/en-us/sql/sql-server/failover-clusters/troubleshoot-orphaned-users-sql-server : correspondencia SID de principal INSTANCE.

Runner separado, default PLAN_ONLY. Reaproveita exatamente as funcoes de isolamento/recursos/cleanup/readiness comprovadas do runner readiness. Imagem local fixada, sem download, network none, sem portas/volumes/binds, CPU2 RAM3g, recursos host guard 8GiB antes e 5GiB apos readiness, zero acoes, disco10GB, deadline SQL 120s. SQL por pipe/base64 in-container no loopback numerico, apenas marcadores autorizados/numeros erros no log. SQL fixture pinado em memoria, GUID e senhas sinteticas aleatorias. Nenhum dado/credencial/backup/SID operacional. Snapshot nove servicos original inalterado e cleanup por GUID/label/ID.

1. DB Fixture GUID, owner e login runtime sinteticos; role com SELECT e DENY UPDATE/DELETE, sem server role. Provar acesso inicial.
2. RED runtime: drop apenas login efemero, confirmar SID INSTANCE orfao e owner valido, EXECUTE AS USER exige exatamente 15517. GREEN: recriar login sintetico com mesmo SID e desativar; deve manter identidade, role, denies e ACL/membership bidirecionalmente iguais. Se login desativado nao permitir probe, abortar sem habilitar.
3. RED owner: backup COPY_ONLY/CHECKSUM exclusivamente DB sintetico dentro do filesystem descartavel, drop DB e login owner, restore sob SA com CHECKSUM, exigir ONLINE/nome/DB_ID e trust/chaining/broker false. Confirmar dbo SID sem login e runtime mapeado desativado. Modulo EXECUTE AS OWNER exige 15517; runtime EXECUTE AS USER testado independentemente. GREEN owner somente no fixture: ALTER AUTHORIZATION TO sa, confirmar modulo funciona. Nao se propoe owner sa como correcao do ambiente real; apenas controle positivo do teste.
4. Encerrar e destruir container exato com todos os artefatos sinteticos, nenhum prune. Um ensaio apenas apos janela exclusiva e revisao. 10 guardas estruturais aprovadas. Nenhum SQL executado ainda; sem afirmar reproducao ou correcao.

Mesmo que as classes sejam reproduzidas, a causa da tentativa real continua hipotese ate diagnostico especifico atraves de metadados agregados/phase receipts em nova copia devidamente autorizada. Nao pular probe, alterar identidades ou configuracoes de seguranca operacionais.

Revisao do runner: RED offline exit1 reproduziu a atribuicao prematura de success em READY. GREEN 16/16, exit0: readiness usa estado separado, catch redefine success=false, apenas sete receipts exatos em ordem com exit SQL0 e sem numeros/markers desconhecidos permitem success, e cleanup obrigatorio para exit0. Testes simulam falha SQL15517 depois de READY, receipt desconhecido/duplicado/incompleto/desordenado e cleanup falho. Apenas marcadores explicitamente allowlisted sao impressos. O caso owner permanece fail-closed: se dbo nao ficar orfao apos restore, ou runtime desativado nao resolver, ou o erro nao for 15517, o ensaio aborta e nao executa ramo GREEN seguinte; nenhuma inferencia sobre a copia real. SQL fixture pinado permanece inalterado e ainda nao executado.
