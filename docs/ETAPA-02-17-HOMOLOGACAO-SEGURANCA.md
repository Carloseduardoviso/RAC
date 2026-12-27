# Etapa 02.17 — Homologação operacional de segurança (ambiente isolado)

Data da execução: 2026-12-02. Máquina: DESKTOP-MI73RHO. Estado: **parcial — etapa não encerrada**.

## Escopo e isolamento

- Ambiente Docker Compose `rac-isolated`, banco exclusivo `RAC_Isolated` no SQL Server 2022 Developer; não foi utilizado banco operacional nem credenciais de corretoras.
- API e SQL Server sem portas publicadas ao host. Interface Web somente `127.0.0.1:15081`; proxy Caddy somente `127.0.0.1:15443`; observabilidade também limitada a loopback.
- Endpoint `/api/health` via Web HTTP e proxy HTTPS retornou `200` e informou `realOrdersEnabled=false`, `testnetOrderEnabled=false`, `environment=SIMULACAO_LOCAL`.
- Certificado HTTPS `tls internal` do Caddy funciona com `curl -k`, mas **não foi homologada a cadeia de confiança no Windows**. Não tratar como TLS público confiável.

## Banco e migrations

- SQL Server saudável após substituição da senha SA de teste que excedia o tamanho aceito pelo container.
- Banco `RAC_Isolated` criado de forma condicional; script idempotente do EF Core 10 gerado e executado com `sqlcmd -I -b` exclusivamente nesse banco.
- O script revelou falha de `CREATE TRIGGER` em bloco condicional da migration `20261202004816_OrganizationRegistry`; a definição foi encapsulada em `EXEC(N'...')`, com corpo `BEGIN...END` e bloqueio de UPDATE/DELETE.
- O script revelou compilação antecipada da coluna `Asset` após `ALTER TABLE` na migration `20261202020524_OrganizationMemberAsset`; o preenchimento foi encapsulado em SQL dinâmico com constantes literais da migration.
- Verificação SQL após correção: **34 migrations**, última `20261202103128_CollectiveMemoryReviewTriggerMetadata`; **21 membros organizacionais**, **12 ativos PAPER preenchidos**, triggers `TR_OrganizationLifecycle_AppendOnly` e `TR_CollectiveMemoryReviews_AppendOnly` presentes, **0 registros na tabela rac.Orders**.

## Serviços e testes de fumaça

- Nove containers iniciados: sql, api, web, proxy, prometheus, blackbox, grafana, alertmanager e container-metrics. SQL, API e Web reportaram `healthy`; os demais reportaram `Up`.
- `GET https://localhost:15443/api/health` retornou `200` com validação TLS relaxada apenas para diagnóstico do certificado local.
- `GET /api/state`, `/api/research/robustness` e `/api/auth/me` sem cookie retornaram `401`.
- Prometheus `/-/ready` e Alertmanager `/-/ready` retornaram `200`.
- Testes focados `OrganizationRegistrySqlTests`, `RacOrganizationProvisioningSqlTests`, `ProductionRiskPolicyHttpHomologationTests` e `AuthenticationModelTests`: **6 aprovados, 0 falhas**.

## Pendências obrigatórias para encerrar 02.17

- [x] Homologar regressão completa do repositório e registrar resultado final: `dotnet test RAC.slnx --no-restore --verbosity minimal` — **807 aprovados, 0 falhas, 6 ignorados, 813 total, duração de 3m40s, exit code 0**.
- [ ] Trocar e validar a senha administrativa padrão do Grafana: acesso `admin:admin` ainda respondia `200` na API local; alteração está sujeita à revisão de segurança do acesso remoto. **Não considerar Grafana homologado até a troca.** A tentativa de troca por ferramenta remota foi bloqueada e encaminhada à revisão; nenhuma alteração de senha foi confirmada.
- [ ] Confirmar a persistência segura de segredos e aplicação efetiva das opções de autenticação após reinícios.
- [ ] Configurar administrador RAC com `RAC.AdminSetup` em terminal interativo e comprovar login, logout, lockout, CSRF, sessão e restrições de função no ambiente implantado.
- [ ] Homologar TLS com certificado/CA confiável apropriado, identidade SQL de menor privilégio e políticas de rotação; o laboratório ainda usa `sa` e `TrustServerCertificate=True` no enlace interno.
- [ ] Executar backup/restauração isolada, restart, parada de emergência, persistência do bloqueio de risco, rollback, monitoramento e confirmação de alertas; registrar responsáveis e evidências.
- [ ] Confirmar ausência de ordens financeiras e de ativação não autorizada ao final; revisar documentação e aprovar fechamento humano.

**Conclusão:** este laboratório confirma inicialização, esquema, isolamento e verificações iniciais; não representa homologação completa de produção nem autorização para operar em Testnet ou com dinheiro real.

## Evidencias adicionais — 2026-12-02

- TLS local: curl com CA exportada do Caddy, sem -k, validou cadeia e hostname; --ssl-no-revoke necessario no Windows. Revogacao e TLS de producao pendentes. Health 200 e state anonimo 401.
- Backup RAC_Isolated_20261202163531.bak: COPY_ONLY, CHECKSUM, COMPRESSION e VERIFYONLY aprovados. Restore RAC_RestoreDrill_20261202163531, CHECKDB sem erros, 34 migrations, 21 membros, 49 tabelas rac, zero ordens. Ensaio de restore e verificacao: 1,70 s. Dez tabelas com contagens iguais; checkpoint e historico organizacional sem divergencias na comparacao realizada.
- Ensaio sintetico somente na copia: mensagem individual, memoria coletiva vinculada a publicacao ficticia, auditoria e bloqueio ativo. Backup RAC_SyntheticDrill_20261202.bak restaurado em RAC_SyntheticRecovery_20261202, CHECKDB sem erros; um registro de cada tipo recuperado, zero ordens e TestnetOrders, zero bloqueios sinteticos no original. Nao comprova comportamento do motor sob bloqueio. Backups ainda na mesma instancia; copia externa protegida pendente.
- Restart controlado API/Web/Caddy: health HTTPS 200, SQL saudavel, API/Web posteriormente healthy, state anonimo 401, flags financeiras false. Comando completo 4,87 s.
- Prometheus: cinco alvos UP. Alerta RacContainerMetricsStale disparado por falta de publicacao no diretorio montado. Publisher recebeu parametro MetricsDirectory preservando default anterior. Tarefa Windows RAC-Isolated-ContainerMetrics a cada minuto, usuario interativo, privilegio limitado, IgnoreNew; execucoes confirmadas com retorno 0. Nove containers reportaram running=1. Sete regras inactive/health ok apos recuperacao. Coleta depende de sessao Windows conectada; teste de indisponibilidade controlada e entrega externa de notificacoes pendentes. Alertmanager tem receptor local sem destino externo.
- Etapa continua aberta: administrador RAC, Grafana, comportamento do bloqueio no motor, parada de emergencia, copia externa, TLS/SQL de producao e demais controles operacionais.
## Ensaios de alertas e parada externa

- Web interrompido no projeto rac-isolated: RacServiceUnavailable pending -> firing, recebido pelo Alertmanager, Web reiniciado e alerta normalizado. Processo 121,87 s, exit 0. Nove containers recuperados. Entrega externa ainda pendente.
- API interrompida externamente com restart=no; estado exited confirmado apos 15 s. Politica unless-stopped restaurada e API reiniciada em simulacao local, flags de ordens false. Processo 24,78 s, exit 0. Amostra Prometheus ainda indicava probe_success=1 durante a parada curta; indisponibilidade HTTP da API nao comprovada nesse ensaio. Nao comprova bloqueio externo persistente atraves de reboot nem retomada operacional autorizada.
- TestnetSqlRecoveryIntegrationTests e ProductionRiskGateTests: 14 aprovados, zero falhas, zero ignorados, exit 0. Testes isolados; nao equivalem a homologacao operacional completa.
## Homologacao HTTP focada em banco descartavel - 2026-12-02

- Executado `dotnet test RAC.slnx --no-restore --filter 'FullyQualifiedName~ProductionRiskPolicyHttpHomologationTests|FullyQualifiedName~ProductionRiskPolicyAuthorizationTests|FullyQualifiedName~ProductionRiskPolicyHardeningTests|FullyQualifiedName~ProductionRiskPolicySqlIntegrationTests|FullyQualifiedName~ProductionRiskPolicyStoreTests|FullyQualifiedName~AuthenticationModelTests|FullyQualifiedName~TestnetSqlRecoveryIntegrationTests' --verbosity minimal` no DESKTOP-MI73RHO.
- Resultado: 21 aprovados, 0 falhas, 0 ignorados, 21 total, 20 s de testes, processo 36,88 s, exit code 0.
- A homologacao HTTP usa subprocessos em loopback e bancos SQL descartaveis com nomes aleatorios; nao muda nem comprova as credenciais ou autenticacao operacional do RAC implantado.
- Permanecem pendentes: administrador interativo RAC em ambiente implantado, Grafana, notificacoes externas, TLS/SQL adequados a producao, verificacao do comportamento operacional do bloqueio persistente e aprovacao humana de fechamento.
## Administrador implantado e persistencia - 2026-12-02

- Operador executou RAC.AdminSetup interativamente no container isolado e confirmou criacao do administrador e login no painel. Senha nao compartilhada.
- Consulta SQL antes e depois de restart da API: um administrador ADMIN ativo, AUTH_BOOTSTRAP=1, SIM_CLOSE=2, SIM_CONTROL_START=1, SIM_OPEN=2, SIM_RISK_LOCK=1, contagens preservadas.
- Health HTTPS apos restart: status ok, SIMULACAO_LOCAL, realOrdersEnabled=false, testnetOrderEnabled=false. GET /api/auth/me anonimo retornou 401. Processo 3,75 s, exit 0.
- Nao comprova sessao autenticada apos restart, logout operacional ou auditoria especifica de login. Bloqueio do motor ainda requer verificacao de estado e comportamento.
## Ensaio direto do motor persistente - 2026-12-02

- No DESKTOP-MI73RHO, caminho `C:\Users\Carlos Eduardo\source\repos\RAC`, foi executado `dotnet test RAC.slnx --no-restore --filter FullyQualifiedName~PersistentEngineRiskRecoveryTests --verbosity minimal`: 1 aprovado, 0 falhas, 0 ignorados, exit 0.
- `PersistentEngineRiskRecoveryTests` usa banco LocalDB descartavel com nome GUID, migra esquema, grava checkpoint sintetico Running=true/RiskLocked=true e um RiskLock ativo; instancia o RacPersistentEngine duas vezes, valida que ambas iniciam pausadas/bloqueadas e que START e RESET falham sem alterar o checkpoint. Confere persistencia do RiskLock e ausencia de Orders e TestnetOrders; remove o banco ao final.
- Regressao completa `dotnet test RAC.slnx --no-restore --verbosity minimal`: 808 aprovados, 0 falhas, 6 ignorados, 814 total, 4m04s de testes, processo 269,96s, exit 0. Os seis skips previstos nao representam ensaios operacionais realizados.
- Este teste nao altera o RAC_Isolated nem comprova autenticacao operacional, restart de containers com sessao ativa, logoff, seguranca do Grafana, notificacoes externas, backup externo protegido, TLS/SQL de producao ou rollback. A etapa 02.17 permanece ABERTA e nao autoriza ordens reais ou Testnet.
## Verificacao operacional read-only adicional - 2026-12-02

- DESKTOP-MI73RHO, diretorio RAC: repositorio main sincronizado com origin/main; commit a8a39c2 ja continha teste PersistedEngineRiskRecoveryTests e evidencia de 808 aprovados, zero falhas, seis ignorados (814 total). Nao houve necessidade de repetir commit ou testes.
- Nove containers do projeto Docker rac-isolated em execucao; SQL, API e Web com healthcheck healthy. Politica de restart da API: unless-stopped.
- Consultado GET http://127.0.0.1:13000/api/user com Basic admin:admin: retornou HTTP 401. Evidencia de que a senha padrao nao autenticou nesta consulta; nao comprova rotacao efetiva, login com credencial nova, persistencia, ACL ou homologacao completa do Grafana. Historico anterior citava HTTP 200, portanto a condicao mudou ou requer reconciliacao com trilha de auditoria.
- Codigo da API confirma POST /api/auth/logout com autorizacao, SignOutAsync, e login com bloqueio de cinco tentativas por 15 minutos, cookie de oito horas; nao houve teste de logout com cookie operacional apos restart. A autenticacao e a sessao operacional ainda necessitam evidencia independente.
- Nenhum container ou processo encerrado, nenhuma credencial exibida ou alterada, nenhum risco financeiro liberado. PVHSAUDE nao acessado.
- Ainda pendentes: teste operacional logout/sessao, auditoria da senha Grafana e segredo persistente, alerta externo, backup externo protegido, rollback controlado, identidade SQL/TLS de producao e homologacao humana. Etapa 02.17 continua aberta.
## Sessao operacional e carregamento inicial

- Usuario confirmou logout e novo login, seguidos de restart exclusivo da API rac-isolated-api-1. Docker apresentou healthy apos 36 segundos; usuario confirmou sessao preservada ao atualizar a pagina. Evidencia manual, sem teste de recriacao do container.
- Corrigido carregamento inicial em index.html/app.js: formulario oculto ate resolucao da sessao, indicador de verificacao e cache bust v35. Sem alteracao de autorizacao no servidor.
- Testes focados de autenticacao e homologacao HTTP: quatro aprovados, zero falhas, zero ignorados. Sintaxe JS e diff verificados apos ajuste do seletor. Validacao visual e implantacao ainda pendentes.
- Implantacao Web bf6ce40 concluida em 10,65 s, exit 0. Imagem anterior preservada com tag rac-isolated-web:rollback-bf6ce40. HTML e JS atualizados confirmados via HTTPS local, auth/me anonimo 401. API e SQL nao recriados, health realOrdersEnabled=false e testnetOrderEnabled=false. Validacao visual pelo usuario e ensaio de rollback ainda pendentes.

## Rollback Web e preparacao SMTP
- Processo 26708: rollback Web e retorno a imagem atual aprovados, HTTPS e auth/me 401 em ambas as versoes, API e SQL com IDs e StartedAt inalterados, flags financeiras false. Regressao ainda em andamento na coleta desta evidencia.
- Modelo SMTP com TLS obrigatorio, senha em arquivo externo e envio de resolucao preparado e validado com amtool. Nao ativado; servidor, remetente, destinatario e segredo local ainda precisam ser definidos. Backup externo sem destino definido.
- Inspecao: volume Grafana presente; API sem volume dedicado para chaves; compose.env possui leitura adicional por CodexSandboxUsers. Nao foram alteradas ACLs nem credenciais.

- Regressao apos rollback Web: processo 26708 concluido exit 0, 808 aprovados, 0 falhas, 6 ignorados, 814 total, 3m26s de testes. API e SQL preservados. Chaves DataProtection atualmente no filesystem do container, sem volume dedicado; persistencia apos recriacao e criptografia em repouso nao homologadas.

- Overlay opcional compose.alertmanager.email.yaml preparado e validado com compose config --quiet, sem ativacao. Configuracao e senha SMTP devem ser arquivos locais externos ao Git, montados somente leitura. Caminhos ficticios usados apenas na validacao estrutural; entrega real pendente.

- Processo 31144: 20 testes focados PAPER/Testnet/HTTP aprovados, zero falhas ou skips, exit 0. Consulta operacional somente leitura: TestnetOrders=0, RiskLocks ativos=1, PaperAccounts=1. Nao comprova retomada autorizada nem libera bloqueio.
- Overlay opcional compose.api.keys.yaml validado estruturalmente com compose config --quiet. Nao ativado: requer diretorio protegido, migracao segura das chaves existentes, permissoes UID 1654 e criptografia em repouso. Nao representa homologacao de persistencia.

- Overlay compose.api.sql-secret.yaml preparado para o mecanismo RAC_SQLSERVER_CONNECTION_FILE existente, com montagem somente leitura e remocao da conexao direta do ambiente (validacao estrutural Compose). Nao ativado: identidade SQL restrita, ACL, certificado confiavel e teste de conexao ainda necessarios.

## Consolidacao da homologacao local e gates de producao
- Regressao 808/0/6 e testes focados PAPER/Testnet 20/0/0 aprovados. Rollback Web, backup/restore local, monitoramento interno, login/logout e restart autenticado comprovados. TestnetOrders=0 e RiskLocks ativos=1 na ultima consulta.
- Inspecao adicional: arquivo DataProtection com modo 600 e proprietario app; diretorio 755, sem volume persistente. Nove containers ativos, API/Web/SQL healthy. Overlays SMTP, SQL secret e chaves preparados, nao ativados.
- Gate de producao permanece ABERTO: persistencia e criptografia de chaves, identidade SQL restrita e TLS confiavel, protecao de segredos, Grafana, entrega SMTP real, backup externo protegido, homologacao operacional e aprovacao humana. Nao autoriza ativacao financeira. SMTP escolhido: email; destino externo de backup indefinido.
- Nao repetir regressao sem mudanca executavel. Desenvolvimento independente pode prosseguir mantendo este gate aberto, mediante decisao do responsavel. Nao marcar 02.17 como integralmente concluida.

- Diretorio DataProtection operacional restringido de 755 para 700, arquivo 600 preservado, health HTTPS ok e flags financeiras false. Dockerfile atualizado para criar diretorio 700 como usuario app; imagem de validacao construida e inspecionada sem rede. Imagem operacional nao recriada. Persistencia e criptografia em repouso continuam pendentes.

## Migracao operacional das chaves de sessao - 2026-12-02

- Chave de DataProtection existente copiada para o volume Docker externo `rac-isolated_api-dpkeys` e conferida por SHA-256, sem divulgar seu conteudo. O volume eh exclusivo do RAC.
- `compose.api.keys.yaml` atualizado para montar o volume em `/home/app/.aspnet/DataProtection-Keys`, preservando o material ao recriar a API. A API foi recriada com `--no-deps --no-build` e o overlay, sem recriar SQL ou Web. Resultado: API healthy, HTTPS disponivel, flags financeiras false; auth/me anonimo retorna 401.
- Diretorio no container recriado: modo 700, chave modo 600, proprietario `app`. A validacao de sessao autenticada apos esta recriacao e a criptografia em repouso NAO estao comprovadas.
- Todo comando futuro de recriacao da API deve incluir `-f compose.api.keys.yaml`, ou o novo container nao tera o volume montado. Guardar backup seguro e procedimento de recuperacao das chaves; nao remover o volume.
- Nenhum bloqueio financeiro foi alterado, nem qualquer servico do PVHSAUDE acessado.
## Revisao de credenciais locais e gates remanescentes

- Volume de chaves `rac-isolated_api-dpkeys` ativo na API apos recriacao, permissoes 700/600, chave original conferida por hash. Nenhuma senha ou chave foi divulgada.
- API e SQL healthy; HTTPS local respondeu em SIMULACAO_LOCAL, com realOrdersEnabled=false/testnetOrderEnabled=false.
- Grafana: Basic admin:admin em /api/user retorna 401; apenas prova rejeicao dessa credencial, sem demonstrar rotacao, politica de senha ou controle administrativo completo.
- `compose.env` local: ACL ainda inclui `CodexSandboxUsers` com ReadAndExecute. Tentativas de retirar essa permissao por PowerShell nao foram confirmadas; a segunda encontrou falta de privilegio SeSecurityPrivilege. A ACL foi reinspecionada e continua contendo o grupo. Nenhum segredo foi exibido.
- SQL: conexao operacional ainda utiliza `sa` e `TrustServerCertificate=True`; sobreposicao de segredo SQL pronta, mas identidade de menor privilegio, cadeia TLS confiavel e rotacao permanecem abertas.
- Alertmanager SMTP continua somente preparado, sem entrega real; destino externo para backup ainda indefinido. Nao aprovar producao antes de resolver os gates.
- Perfil SQL rac_runtime preparado em deploy/sql/runtime-role.sql. Ensaio transacional no banco restaurado RAC_RestoreDrill_20261202163531, processo 27176: SELECT/INSERT/UPDATE/DELETE permitidos no esquema rac, ALTER e CREATE TABLE negados; leitura TestnetOrders=0; ROLE_PROBE_OK e rollback. Teste de permissoes, nao de escrita efetiva nem de conexao operacional. Identidade de login, restricoes por tabela, TLS e substituicao de sa pendentes.

- Perfil rac_runtime implantado transacionalmente em RAC_Isolated (processo 23844), com protecao adicional dos quatro historicos append-only. AssignedMembers=0; API healthy. Commit f3bcf55 sincronizado. Identidade de login e troca da conexao sa ainda pendentes.

## Verificacao de continuidade da etapa 02.17 - 2026-12-02 21h (local)

- Confirmado commit `ee353dd` na branch `main` sincronizada com `origin/main`; teste sintetico de protecao de dados comprova rejeicao de certificado incorreto e recuperacao com certificado original. Tres testes focados passaram, zero falhas; suite completa anteriormente: 810 aprovados e 6 ignorados, zero falhas (816 total). Nao equivale a migracao das chaves em uso.
- Imagem `rac-api:dp-validation` compilada, executada offline com usuario nao privilegiado UID 1654 e pasta com permissao 700; inicializacao com criptografia obrigatoria sem certificado foi corretamente rejeitada. A imagem nao foi promovida ao ambiente operacional.
- Nove containers seguem Up; API, Web e SQL healthy. Volume `rac-isolated_api-dpkeys` montado na API; endpoint HTTP loopback `/api/health` indicou `SIMULACAO_LOCAL`, `realOrdersEnabled=false`, `testnetOrderEnabled=false`; arvore Git limpa.
- Migracao das chaves operacionais para ring criptografado exige certificado e armazenamento protegidos, copia de recuperacao, planejamento de invalidacao de sessao e aprovacao do operador; nao foi ativada. `docs/DATA-PROTECTION-MIGRATION.md` registra o procedimento de cutover e rollback.
- GATES AINDA ABERTOS: validacao de credenciais e politicas do Grafana, ACL de `compose.env`, autenticacao administrativa e evidencia completa de sessao, TLS SQL confiavel e login dedicado de menor privilegio (sem `sa`), SMTP externo testado, backup externo protegido, teste de recuperacao operacional/continuidade, RPO/RTO e aprovacao humana formal.
- Decisao: **etapa 02.17 NAO encerrada**. Nao habilitar ordens Testnet ou reais, nao remover bloqueios de risco e nao migrar chaves sem autorizacao operacional.

- Homologacao Linux: SDK Docker 10.0.404, processo 23752, seis projetos restaurados e compilados, RacDataProtectionTests 3 aprovados/0 falhas/0 ignorados, exit 0, 58.08s. Container descartavel com copia do codigo; sem montagem de chaves operacionais. Recuperacao entre provedores e rejeicao de certificado incorreto/ausente confirmadas; nao equivale a recriacao operacional nem migracao do key ring.

- Grafana: auditoria processos 30836/28168, porta loopback 13000, UID 472, provisionamento somente leitura, health 200 e tres endpoints privados 401. Processo 12972 reduziu permissao do diretorio de dados de 777 para 750 sem reiniciar; escrita pelo proprietario e respostas HTTP preservadas. Processo 10640 confirmou modo 750, UID 472, GID 0 e health 200. Persistencia apos recriacao e validacao administrativa ainda pendentes. SQL: processos 32228/5976 confirmaram quatro GRANT no esquema rac, oito DENY nos quatro historicos, zero membros e login dedicado inexistente. Provisionamento bloqueado pela ferramenta; requer administrador autorizado.

- Homologacao pos-implantacao Grafana: processo 31096 concluiu recriacao exclusiva; processo 12804 confirmou diretorio de dados modo 750 UID 472/GID 0, banco grafana.db presente, escrita permitida, seis variaveis de politica presentes no container e endpoints HTTP health 200 e tres endpoints privados 401. O volume nomeado rac-isolated_grafana-data foi mantido; demais oito containers permaneceram ativos, sem recriacao observada. Uma verificacao auxiliar com shell composto falhou por quoting; repetida com comandos separados e aprovada.

- HTTPS Grafana: Caddy atende grafana.localhost na porta HTTPS existente 15443, com certificado interno emitido para grafana.localhost; reverse proxy para grafana:3000. Teste curl -k: /api/health 200, /api/user 401, /api/search 401, /api/admin/settings 401. GF_SECURITY_COOKIE_SECURE=true aplicado. Containers proxy e Grafana recriados; demais sete containers mantiveram-se ativos. Volume e permissao 750/UID472 preservados. Clientes precisam confiar na CA interna Caddy para remover aviso TLS; acesso local via https://grafana.localhost:15443, resolucao local de nome requerida.

- Auditoria de backup 2026-12-02: SQL Server RAC_Isolated gerou backup temporario com CHECKSUM e COMPRESSION; RESTORE VERIFYONLY WITH CHECKSUM confirmou conjunto valido; DBCC CHECKDB executado sem mensagens de erro; arquivo 708608 bytes, modo 640, owner 10001:10001, SHA256 cdd1b33b0e3be92e58b581b562918b7fa3e2560cc98eeb483b11a8153cfc054f. Arquivo de ensaio removido apos verificacao. Este ensaio nao comprova destino externo, retencao, criptografia em repouso, agendamento ou RPO/RTO. Documentacao anterior MVP 1.6.3.5 registra restore isolado com MOVE, CHECKSUM e DBCC CHECKDB aprovados; banco operacional nao alterado.

- Pasta backups/ criada no repositorio RAC com README e regra .gitignore para manter artefatos fora do Git. Backup COPY_ONLY do RAC_Isolated gerado no SQL Server, CHECKSUM e COMPRESSION; RESTORE VERIFYONLY aprovado; copiado para backups/RAC_Isolated-20261202-213833.bak (708608 bytes); SHA256 5304994E243BACEB3B462E7D7DB63FB9FDBC757137DF2D3BF2D1D73EA6922AFB conferido com arquivo .sha256. Arquivo temporario no container removido. Backup armazenado no mesmo host/repo, nao e copia externa nem cifrada em repouso; agendamento, retencao e destino independente permanecem pendentes.

- Script tools/Backup-RacSql.ps1 criado e executado com sucesso. Gera COPY_ONLY + CHECKSUM + COMPRESSION, executa RESTORE VERIFYONLY, copia o .bak para backups/, calcula e confere SHA-256, registra backup.log e aplica retencao configuravel (padrao 14 dias) somente a arquivos RAC-<database>-*.bak apos sucesso. Execucao 2026-12-02: RAC_Isolated, 708608 bytes, SHA256 745E9B7270DB33695C29FAD4C4020D489AD5D48910310B861E0FBA842868BDFF. Agendamento ainda nao criado; backups permanecem no mesmo host, sem criptografia em repouso e sem copia externa.

- Agendamento Windows: script Backup-RacSql.ps1 validado manualmente. Tentativa de registrar RAC-SQL-Backup-Daily as 02:00 com usuario atual falhou por acesso negado (HRESULT 0x80070005); schtasks tambem nao criou a tarefa devido a parsing de argumento. Nenhuma tarefa foi criada. Requer execucao administrativa autorizada; tarefa deve rodar no contexto do usuario que acessa Docker Desktop, com sessao iniciada e Docker Engine ativo. Agendamento diario 02:00, StartWhenAvailable e IgnoreNew propostos; testar LastTaskResult e backup.log apos criacao.

- Tarefa RAC-SQL-Backup-Daily registrada no Task Scheduler para 02:00 diariamente, contexto interativo do usuario atual, sem elevar privilegios; proxima execucao 2026-12-03 02:00 (-04). Teste imediato Start-ScheduledTask executou, mas LastTaskResult=1 e nao gerou novo .bak; o ultimo log SUCCESS permanece da execucao manual anterior. Agendamento existe mas execucao automatizada ainda NAO homologada. Investigar contexto Docker/variaveis do processo da tarefa antes de confiar na rotina. Nao declarar backup automatico operacional ate LastTaskResult=0 e novo arquivo + SHA256 conferidos.

- Correcao do agendamento: tools/Backup-RacSql.ps1 corrigido para inicializar BackupDirectory apos o bloco param, evitando PSScriptRoot vazio em execucao nao interativa. Tarefa RAC-SQL-Backup-Daily atualizada e executada via Task Scheduler em 2026-12-02 21:44 (-04); LastTaskResult=0, proxima execucao 2026-12-03 02:00. Novo arquivo backups/RAC-RAC_Isolated-20261202-214403.bak (708608 bytes), RESTORE VERIFYONLY aprovado pelo script, SHA256 5952FB32A23D9C13703F281FC1AFBFAAA2BEC7663837A6F678E337848BB34CBC conferido com .sha256 e registro SUCCESS em backup.log. Execucao usa usuario interativo e depende da sessao/Docker Desktop ativo; monitorar proxima execucao agendada.

- Monitoramento de backup implementado em tools/Monitor-RacSqlBackup.ps1. Valida tarefa RAC-SQL-Backup-Daily (LastTaskResult=0), existencia, idade maxima 30h, tamanho e SHA-256 do backup mais recente; registra SUCCESS/ERROR em backups/backup-monitor.log e falhas tambem em backup.log. Teste manual e tarefa RAC-SQL-Backup-Monitor aprovados com LastTaskResult=0; monitor agendado diariamente as 02:30, apos backup das 02:00. Notificacao externa por e-mail/webhook nao configurada por ausencia de destino/credenciais SMTP; alerta atual e local em arquivo de log. Tarefas dependem da sessao interativa e Docker Desktop.

- Preparacao de escrow da chave: adicionadas ao modulo RacBackupCrypto.psm1 funcoes para empacotar material de chave AES/HMAC com senha fornecida interativamente (SecureString), PBKDF2 600.000 iteracoes, AES-256-CBC e HMAC-SHA256. Teste de exportacao e validacao do pacote passou usando senha temporaria de teste; artefato descartavel removido e chave operacional inalterada. Nenhum pacote de recuperacao de producao foi criado, pois requer senha escolhida pelo operador e destino independente. A unidade F: e volume fixo local e nao foi usada como offsite. Restauracao em outro perfil/computador e teste de desastre ainda pendentes; exportacao nao homologada como recuperacao completa.

- Recuperacao independente da chave implementada: `tools/Export-RacBackupRecovery.ps1` exporta pacote `.rackey` protegido por senha e SHA-256; `tools/Restore-RacBackupRecovery.ps1` valida o sidecar e restaura o material para DPAPI CurrentUser, recusando sobrescrita do destino. Funcao `Restore-RacBackupRecoveryPackage` adicionada ao modulo.
- Teste técnico 2026-12-02: parser PowerShell aprovou os três arquivos; pacote temporário foi gerado, validado e restaurado; material DPAPI restaurado foi comparado byte a byte com a chave operacional (MATCH); artefatos de teste removidos; `git diff --check` aprovado. O primeiro ensaio usou caminho relativo e falhou por resolução de diretório no processo remoto; repetido com caminhos absolutos e aprovado. Não houve alteração da chave operacional.
- Limites ainda pendentes: não foi criado pacote de produção porque o destino externo e a senha operacional ainda não foram definidos; teste ocorreu no mesmo perfil/host, não comprova recuperação em outro computador; cópia offsite e restauração real do banco permanecem pendentes.

- Preparado `tools/Copy-RacBackupOffsite.ps1`: aceita destino UNC ou unidade USB identificada pelo barramento USB; recusa disco local fixo; valida SHA-256 dos arquivos de origem, copia `.bak.enc` e sidecars, verifica hash no destino e cria manifesto JSON. Teste de sintaxe aprovado e teste negativo confirmou que F: (disco local fixo) e recusado sem criar diretorio. Nenhuma copia offsite foi feita, pois ainda nao existe destino identificado/conectado. A homologacao da 02.17 permanece aberta.


- Revisao adicional do modulo de recuperacao: `Test-RacRecoveryPackage` deixou de criar um arquivo DPAPI temporario fixo no perfil; agora compara o material descriptografado diretamente em memoria com a chave operacional e limpa o buffer temporario. Teste repetido com senha correta aprovado e arquivo temporario removido. A implementacao rejeita senha incorreta por verificacao HMAC; teste negativo ainda nao foi repetido nesta rodada. Continua pendente destino externo aprovado pelo operador e validacao em ambiente separado.

- Fortalecimento do monitor: `Monitor-RacSqlBackup.ps1` agora valida nao apenas tamanho/idade/SHA-256 do arquivo cifrado, mas tambem executa verificacao HMAC-SHA256 e descriptografia AES-256 do backup mais recente, removendo o plaintext temporario ao final. `Test-RacBackupEncryptedFile` passou a aceitar `OriginalSha256` vazio para verificacao criptografica/autenticidade sem hash de origem previamente armazenado; quando informado, continua comparando o hash original como antes.
- Testes em 2026-12-02: sintaxe dos scripts aprovada; monitor executado e registrou `cryptographic_validation=HMAC_AND_AES_DECRYPTION`; arquivo temporario de plaintext removido; copia descartavel de backup adulterada em byte foi rejeitada por HMAC; arquivo de teste removido. Agendamentos diarios continuam habilitados e ultima execucao do backup reportou LastTaskResult=0.
- Limites: isso comprova autenticidade e descriptografia local, mas nao substitui restore do banco SQL nem copia externa. Destino offsite ainda nao foi definido/conectado.


## Decisao de escopo do operador — 2026-12-02

O operador definiu que, neste momento, a prioridade e concluir as etapas necessarias para deixar o RAC funcionando em simulacao local. HD externo, NAS, nuvem e copia offsite ficam explicitamente DEFERIDOS para uma melhoria futura e nao devem consumir o ciclo atual de implementacao. Nao criar destino presumido nem transferir dados para outra particao local.

A ausencia de copia offsite nao deve bloquear a estabilizacao do RAC em simulacao local, desde que o risco residual seja documentado e o backup/restauracao local permaneça validado. Esta decisao nao representa homologacao de producao, nao autoriza Testnet nem ordens reais e nao dispensa os controles locais de seguranca, persistencia, autenticacao, risco e recuperacao.

## Smoke test operacional apos decisao de escopo — 2026-12-02

- Nove containers do projeto `rac-isolated` em execucao: proxy, Grafana, API, Web, SQL, Prometheus, Blackbox, container-metrics e Alertmanager. API, Web e SQL com healthcheck healthy; demais containers em estado Up.
- `GET https://localhost:15443/api/health`: HTTP 200, `environment=SIMULACAO_LOCAL`, `realOrdersEnabled=false`, `testnetOrderEnabled=false`.
- Web `http://localhost:15081/`: HTTP 200.
- Rotas privadas `/api/state` e `/api/auth/me` sem sessao: HTTP 401 (bloqueio esperado).
- Prometheus: cinco alvos ativos reportaram `up` (rac-container-metrics, rac-http x2, rac-prometheus, rac-sql-tcp).
- Grafana direto em loopback e via host HTTPS: health HTTP 200; `/api/user` e `/api/search` anonimos HTTP 401 (acesso privado esperado).
- Testes somente leitura; nenhum container reiniciado, nenhuma credencial alterada, nenhuma ordem criada e nenhum bloqueio de risco removido.
- Limites: este smoke test comprova disponibilidade e isolamento basico no momento da consulta, nao autentica login administrativo Grafana, nao comprova sessao autenticada RAC, alertas externos, SQL runtime least-privilege/TLS de producao, parada/retomada completa ou aprovacao de producao.

## Recuperacao local criptografada - 2026-12-03
- Host 080001325ADPLAN: tarefas RAC-SQL-Backup-Daily e RAC-SQL-Backup-Monitor registradas e executadas com resultado 0. Backup cifrado de 872512 bytes; SHA256, HMAC e AES verificados.
- Ensaio processo 31236: RESTORE DATABASE com CHECKSUM e MOVE exclusivos, 962 paginas, DBCC CHECKDB sem erros, 38 tabelas restauradas, zero Orders e TestnetOrders na copia, zero Orders no original. Banco temporario removido, DB_ID NULL. Sem substituicao do original.
- Modulo aceita destino de restauracao opcional sem sobrescrita. Rotina de ensaio ainda nao empacotada em script dedicado. Offsite deferido; producao nao homologada.

- Script reutilizavel tools/Test-RacSqlBackupRestore.ps1 criado e executado (processo 26224, exit 0): SHA256, HMAC/AES, VERIFYONLY, RESTORE com MOVE exclusivo, CHECKDB, 38 tabelas, zero Orders/TestnetOrders e limpeza do banco temporario confirmada. Escopo exclusivo de ensaio local.

## Persistencia de chaves no host 080001325ADPLAN - 2026-12-03
- Chave original migrada para volume externo rac-isolated_api-dpkeys; UID/GID 1654, diretorio 700, arquivo 600. SHA256 identico antes/depois.
- API recriada isoladamente com overlays de chaves e rede egress existente; nove containers online, API HTTP 200, simulacao local, ordens reais e Testnet desabilitadas.
- Sessao autenticada apos recriacao e criptografia em repouso ainda pendentes. Nenhuma senha registrada no repositorio.

## Revalidacao de backup e recuperacao - 2026-12-21
- Backup manual criptografado: 36421696 bytes, SHA-256 DC2AA09870FBB482E812497A5B733A7797AC96D546C1E96B61D3F2894F06D37F; RESTORE VERIFYONLY aprovado.
- Restauracao isolada: 54 tabelas, 24834 paginas, DBCC CHECKDB aprovado, banco temporario removido.
- Tarefas RAC-SQL-Backup-Daily e RAC-SQL-Backup-Monitor reativadas; execucoes iniciadas manualmente pelo agendador as 10:37, ambas com retorno 0.
- Backup agendado: 36892736 bytes, SHA-256 8CD7765F01A48C119F14416233DC1F30EE4ECD00D1FA8A6A72EB8884439F60EB; monitor confirmou HMAC e descriptografia AES.
- Onze backups antigos e respectivos hashes preservados localmente antes da retomada da retencao de 14 dias.
- Pendencias: causa historica das falhas nao comprovada, execucao no horario natural ainda nao observada, dependencia de sessao interativa e Docker Desktop, backup externo e homologacao integral. Nenhuma ordem financeira executada.

## Ensaio de migracao e rollback DataProtection - 2026-12-21
- Testes isolados RacDataProtectionTests: 6 aprovados, zero falhas ou ignorados, processo 10268, exit 0. TRX SHA-256 2DF65AF2397DF36333A6428036531EF496556BEDE7587153F715DA962079E527.
- Novo teste comprova que o overlay nao altera a chave legada; um ring novo criptografado rejeita a sessao antiga, preserva a nova sessao entre provedores e permite rollback com o ring original (que rejeita a nova sessao). Certificados e dados exclusivamente sinteticos.
- API operacional healthy, projeto rac-isolated com overlay de persistencia de chaves; overlay de criptografia nao ativo. A validacao operacional de sessao, armazenamento protegido do certificado e cutover autorizado ainda pendentes. Nenhuma recriacao, mudanca de chaves operacionais ou operacao financeira foi realizada.
- Etapa 02.17 permanece aberta; a evidencia suplementar nao substitui homologacao operacional.

## Monitoramento de backup e medicao de recuperacao - 2026-12-21
- Monitor atualizado para rejeitar tarefa desabilitada, retorno diferente de zero, ultima execucao antiga ou futura e timestamp de backup futuro (tolerancia de relogio de cinco minutos); preservados SHA-256, HMAC e AES. Limite de idade existente de 30h por padrao, sem alterar frequencia das tarefas.
- Testes isolados (processo 32668): 13 aprovados, zero falhas ou ignorados, TRX SHA-256 4EE482F8857912E94F84A6C84BC008D1A693DC81FDD2D737950CF2355BF07524. Seis cenarios novos; scheduler e criptografia simulados nos testes negativos.
- Validacao real do monitor candidato (processo 15064) sobre backup local cifrado de 36892736 bytes: SUCCESS, SHA-256 8CD7765F01A48C119F14416233DC1F30EE4ECD00D1FA8A6A72EB8884439F60EB. Tarefas Ready, ultimo resultado 0, proxima execucao natural prevista para 22/12 as 02:00 e 02:30.
- Restauracao temporaria do mesmo backup: 25154 paginas, 54 tabelas, DBCC CHECKDB aprovado, TestnetOrders=0, banco temporario removido (DB_ID NULL). Duracao medida de toda a rotina local 4,177 s, incluindo verificacao, restauracao e limpeza; SQL RESTORE 0,777 s. Idade do arquivo no inicio 5,761 h (proxy de idade do backup, nao RPO garantido). Data/hora UTC 2026-12-21T20:23:00Z.
- Alvos propostos, ainda nao homologados: RPO 24h para backup diario e RTO 60 min para restauracao completa da simulacao local. O limite de alerta de 30h e tolerancia operacional, nao uma garantia de RPO. Ensaio no mesmo host nao mede recuperacao apos perda do host, nem tempo de recuperacao do servico inteiro. Confirmacao de objetivos, teste integrado com checkpoint, bloqueios, autenticacao e recuperacao de servicos, execucao natural do scheduler, alertas externos e demais gates permanecem abertos.
- Nenhuma tarefa reconfigurada, nenhum container recriado, nenhuma chave operacional alterada, nenhuma ordem executada. Atualizacao do script versionado do monitor sera utilizada por futuras execucoes que apontem para a main local.

## Gate opcional de identidade SQL e TLS - 2026-12-21
- Rac:Sql:RequireProtectedRuntime ativa validacao antes de registrar o DbContext: exige arquivo de segredo, identidade SQL dedicada (sem sa ou autenticacao integrada), senha, Encrypt Mandatory/Strict, TrustServerCertificate=False e PersistSecurityInfo=False. Erros nao incluem segredo ou caminho. Os dois overlays SQL secret ativam o gate; simulacao local legada permanece inalterada sem overlay.
- Testes isolados RacSqlConnectionSecretTests: 13 aprovados, zero falhas ou ignorados, processo 11032, TRX SHA-256 FF14D3F4E1B577A808A90E0585B8523A69E274ED55DDDC50A38B4DC0F36C79A6. Casos sinteticos positivos e negativos; nenhuma conexao SQL aberta pelos novos testes.
- Compose: ambos os overlays validos com base e arquivo sinteticos (processo 16896); flag e caminho interno verificados sem imprimir valores externos.
- Configuracao nao comprova permissao efetiva do login, confianca real da cadeia TLS ou acessibilidade do arquivo protegido pelo UID da API. Antes de ativar, provisionar identidade least-privilege e CA confiavel, conferir leitura do historico EF de migracoes (a API consulta GetPendingMigrations), executar smoke test e aprovar cutover. Nao conceder DDL ao runtime. ACL local e provisionamento administrativo ainda pendentes.
- Nenhum segredo operacional lido ou substituido, nenhum container recriado, nenhuma migration executada. Etapa 02.17 permanece aberta.

## Perfil SQL restrito e inicializacao EF - 2026-12-21
- Ajustado deploy/sql/runtime-role.sql para exigir a existencia de dbo.__EFMigrationsHistory antes de modificar grants e permitir apenas SELECT nesse objeto; INSERT, UPDATE, DELETE explicitamente negados. Nenhuma permissao DDL adicionada.
- Ensaio real LocalDB descartavel (processo 30488): 1 teste de integracao aprovado, zero falhas/ignorados, TRX SHA-256 4AF4CC0DA12102287A4E9A2C8564EDDA5B316B9873E03EEA02FBD8EA406545ED. Aplicacao idempotente do script, EXECUTE AS USER de identidade sem login, EF GetAppliedMigrations/GetPendingMigrations e leitura de checkpoint aprovados.
- Verificado HAS_PERMS_BY_NAME: SELECT no historico EF permitido, INSERT/UPDATE/DELETE/ALTER no historico, CREATE TABLE no banco e ALTER no esquema rac negados. Oito tabelas append-only verificadas: SELECT/INSERT permitidos, UPDATE/DELETE/ALTER negados.
- Migrations ocorreram apenas no banco descartavel LocalDB criado pelo teste e removido no finally. Perfil SQL operacional, usuario/login dedicado, cadeia TLS e permissao de segredo nao alterados. Ensaio nao comprova conexao de rede com o login dedicado nem cold start completo da API.
- Gate 02.17 segue aberto; antes do cutover aplicar perfil por administrador autorizado no banco explicitamente selecionado, validar identidade real e acesso TLS, depois smoke test da API sem migrations operacionais.

## Preflight de permissoes efetivas SQL - 2026-12-21
- Modo opcional Rac:Sql:RequireProtectedRuntime agora abre a conexao protegida e verifica permissoes efetivas antes de registrar DbContext/iniciar servicos. Gate somente leitura: exige rac_runtime, rejeita papeis administrativos selecionados, valida DML no schema rac, leitura do historico EF, ausencia de DDL e protecao dos oito historicos append-only. Tempo limite 20s, mensagens de falha sem detalhes de conexao.
- Ensaio integrado LocalDB descartavel e testes de segredo: 14 aprovados, zero falhas/ignorados (processo 26160), TRX SHA-256 084E218653F083773FB475D918942376BE136DE8B0952E5872109DDDC4C33EA6. Aceitou identidade restrita, rejeitou administrador e identidade com db_ddladmin. Configuracao legada fica inalterada enquanto modo protegido estiver desativado.
- Verificacao cobre o perfil conhecido, nao e auditoria exaustiva de todas as permissoes de servidor, esquemas ou objetos. Ainda requer login dedicado real, TLS confiavel e teste integrado de startup com arquivo protegido no container. Nao houve mudanca operacional, nenhuma migration no banco em uso ou ordem financeira.

## Ensaio SQL TLS com CA confiavel e login dedicado - 2026-12-21
- Teste em SQL Server 2022 Docker descartavel com rede interna sem portas publicadas e sem volumes operacionais. Certificados e login exclusivamente sinteticos. OpenSSL validou cadeia e hostname. sqlcmd ODBC 18 conectou com Encrypt habilitado e sem TrustServerCertificate; consulta SELECT pelo login sintetico de acesso restrito aprovada; cliente sem CA confiavel rejeitado por erro de certificado/SSL.
- Primeiro ensaio via processo 24884 interrompido por tratamento de stderr do OpenSSL no Windows PowerShell; limpeza antes de criar rede/container. Ensaio corrigido processo 10024 exit 0; recursos removidos e ausencia verificada.
- Procedimento reproduzivel tools/Test-RacSqlTlsIsolation.ps1 -Execute criado e executado novamente; log SHA-256 E3C024644A0612A619BBEE8936A8F585621B2E1A9D42CE587729BB6147E4A367, TLS_DRILL_OK. Remove containers, rede e arquivos temporarios e verifica ausencia. Nao instala CA no host, nao utiliza segredo real nem banco operacional.
- Resultado comprova conexao TLS pelo cliente sqlcmd e login sintetico, nao a conexao SqlClient da API com certificado/login operacionais ou o perfil completo rac_runtime pela rede. Provisionamento real, cadeia CA na imagem da API, validacao operacional de sessao e cutover autorizado continuam pendentes. Nenhuma ordem financeira ou migration operacional executada.

## Ensaio de rede SQL via codigo .NET da API - 2026-12-21
- Ampliado tools/Test-RacSqlTlsIsolation.ps1 com utilitario RAC.SqlTlsProbe, que chama exatamente RacSqlConnectionSecret.ReadProtectedRuntime e RacSqlRuntimePermissionProbe.ValidateAsync sem iniciar workers. Compilacao Release aprovada; cliente Linux em rede Docker interna.
- SQL Server 2022 descartavel, certificado/CA e identidade exclusivamente sinteticos, objetos minimos para o perfil real deploy/sql/runtime-role.sql. Resultado positivo SqlClient com arquivo de segredo, TLS confiavel e rac_runtime; negativo sem CA; negativo com db_ddladmin adicional. Teste anterior sqlcmd tambem aprovado.
- Processo 26212 exit 0; log SHA-256 A5368BC4A0BFBE8B66EDA9863924939345B3C04421255A4742F8643CB1B93D22. TLS_DRILL_OK e DISPOSABLE_CLEANUP_COMPLETED; ausencia de containers, rede e diretorio temporario verificada.
- Comprova a conexao real de rede e gate .NET da API no ambiente de ensaio, nao inicializacao integral da API, CA na imagem operacional ou leitura de segredo pelo UID nao privilegiado em uso. Banco e login operacionais inalterados; nenhuma migration operacional ou ordem financeira executada. Proximo gate: provisionamento protegido e smoke test de simulacao com autorizacao de cutover.

## Verificador local de ACL de segredos - 2026-12-21
- tools/Test-RacSecretAcl.ps1 -Path <arquivo> inspeciona somente metadados de ACL do arquivo e da pasta imediata; exige DACL protegida, proprietario aprovado, sem ACE Allow para SIDs fora do usuario atual, SYSTEM e Administradores locais, e rejeita reparse points no caminho. Nao le nem altera o conteudo ou ACL.
- Ensaio Windows sintetico real tools/Test-RacSecretAclSynthetic.ps1 -Execute (processo 3908, exit 0, log SHA-256 2E02840F9827182804307A677A1C1717CE5AEAF04FF05808AFDA9DC022D673F0): cinco cenarios aprovados (heranca rejeitada; ACL restrita aceita; Everyone no arquivo rejeitado; Everyone na pasta rejeitado; ACL sintetica restaurada aceita). Artefatos sinteticos removidos.
- O verificador e conservador e nao comprova acessos efetivos completos, permissao de todos os ancestrais, acesso Docker/UID nem privilegios de outros usuarios. Arquivo compose.env operacional nao localizado nos caminhos RAC consultados; ACL operacional e armazenamento protegido continuam pendentes. Nenhum segredo existente foi aberto, alterado ou transferido.

## Cutover autorizado de DataProtection criptografado - 2026-12-21
- Operador autorizou explicitamente recriacao exclusiva da API de simulacao e invalidacao das sessoes existentes, sem alterar SQL, Web ou ordens financeiras.
- Identificado compose.env em %LOCALAPPDATA%/RAC-Isolated; ACL protegida mas CodexSandboxUsers ainda possui ReadAndExecute; nenhum conteudo exibido ou ACL alterada. Nova pasta separada dp-protected-37640362ecf8 com ACL restrita ao usuario atual; PFX e senha de arquivo validados por Test-RacSecretAcl, legiveis pelo UID 1654 somente nos mounts dedicados readonly. Certificado RSA 3072, validade 365 dias, renovacao operacional ainda pendente.
- Backup da chave original (1 XML) protegido com DPAPI CurrentUser, recuperado e comparado por SHA-256 sem exibir segredo. Volume original rac-isolated_api-dpkeys preservado, sem alteracao. Primeira preparacao falhou por quoting da expressao shell (processo 25604), artefatos removidos; preparacao repetida aprovada processo 15860 exit 0.
- Teste offline com certificado efetivo e fonte RacDataProtection da revisao da imagem em uso: primeira compilacao isolada falhou por implicit usings do SDK (23628); segunda aprovada (2220, exit 0), chave XML cifrada e recuperacao entre dois processos, UID 1654, volume descartavel removido. Nenhuma chave operacional exibida.
- Cutover processo 10804 exit 0, mesma imagem rac-isolated-api:validated-30d8e9a, API c66a285e3f88 -> b5f8a273a9aa, oito outros containers mantiveram IDs. Compose baseline/candidato preservaram imagem, redes, mounts existentes e variaveis nao DP. Volume ativo rac-isolated_api-dpkeys-encrypted-37640362ecf8, ENCRYPTED_KEYS=1; API healthy, SIMULACAO_LOCAL, flags real/Testnet false; /api/auth/me e /api/state anonimos 401.
- Overlay local de ativacao: %LOCALAPPDATA%/RAC-Isolated/dp-protected-37640362ecf8/compose.dp-activated.yaml, registrado no container. Toda futura recriacao da API deve preservar a lista de overlays ativa incluindo esse arquivo (nao copiar certificado, senha ou overlay local para Git). Rollback: mesma lista anterior sem overlay dp-activated, volume original preservado; recriar somente API com --no-deps --no-build --pull never, validar health e flags.
- Pendentes: login autenticado e persistencia da sessao real apos recriacao; renovacao/escrow independente do certificado e recuperacao em outro host (offsite deferido); corrigir ACL de compose.env; demais gates 02.17. Nao homologar producao. Nenhuma migration operacional nem ordem executada.

## Confirmacao de login, backup pre-cutover e bloqueio de schema SQL - 2026-12-21
- Operador confirmou login normal apos invalidacao de sessoes e cutover DataProtection. Persistencia da sessao autenticada apos uma nova recriacao ainda nao medida.
- Backup pre-cutover RAC-RAC_Isolated-20261221-180359-bb770827ae70465a8ccc31d8edcdc265.bak.enc, 40812608 bytes, SHA-256 365BB4E54BF54B4DCAA8052E803D8FEC787A71B77C3B924E4A9D5E243A7CC3AD; restauracao em banco temporario, 27770 paginas, 54 tabelas, CHECKDB aprovado, TestnetOrders=0, limpeza confirmada, 4,681 s (processo 22812). Nao mede recuperacao completa da API.
- Operador autorizou provisionamento de identidade SQL exclusiva, TLS e eventual reinicio apenas SQL/API, com backup/rollback, sem migrations operacionais.
- Material TLS operacional preparado, cadeia validada, chave privada em volume dedicado e copia protegida DPAPI; ACL do arquivo de conexao aprovado. Pasta sql-protected-e0fbbdc80724 e volume rac-isolated_sql-tls-e0fbbdc80724 mantidos INATIVOS. O arquivo de conexao contem credencial ainda nao provisionada e nao pode ser ativado.
- Processo 29476: criacao do login dedicada seguida de tentativa transacional de aplicar perfil rac_runtime; Msg 51000; rollback de login confirmado. Consulta somente leitura 19764: login e usuario runtime inexistentes; faltam rac.ImprovementDecisions, rac.ImprovementTransitionRequests, rac.ImprovementTransitionAttestations e rac.ImprovementEvidenceIntegrity. Historico EF presente; ultima migration aplicada 20261203170315_HumanScientificDecisionAudit.
- Codigo main possui 11 migrations posteriores, ate 20261220142713_OrganizationHumanApprovalDeclarations. Nao enfraquecer guard de tabelas append-only ou conceder DDL ao runtime. Aplicacao de migrations no banco da simulacao exige autorizacao especifica, ensaio em copia e backup/rollback.
- SQL e API continuam ativos com a configuracao anterior (API ainda usa identidade administrativa e TrustServerCertificate=True). Nao houve reinicio, ativacao TLS/login ou migration operacional. Nao houve operacao financeira. Etapa 02.17 permanece aberta.

## Ensaio de compatibilidade das 11 migrations pendentes - 2026-12-21
- Script EF idempotente inicial gerado a partir da ultima migration aplicada (processo 28964); compilacao aprovada, 11 CREATE TABLE, sem comandos destrutivos na triagem. SHA-256 C0541F41A1D1819ADF83278A2AF1BCEF65EF54A3F3A52E06F1C0B5FAE9D36007.
- Ensaio exclusivamente sobre copia temporaria restaurada do backup pre-cutover (processo 16136) falhou com Msg 156 porque CREATE TRIGGER precisa ser primeira instrucao do batch. Banco temporario removido (DB_ID NULL); banco original intocado.
- Corrigidas sete migrations para executar o DDL de trigger em batch dinamico EXEC(N...), preservando nomes, tabelas, eventos e mensagens append-only. Novo script EF idempotente gerado com build aprovado (26836), SHA-256 1398730E8EA6E6E1475FDAFA6AFA4C4182725E8A4AA380319AD5E719D0A6E1BB.
- Segundo ensaio (9084 exit 0): restauracao com CHECKSUM; execucao do script duas vezes no banco temporario; 11 migrations novas, 65 tabelas (antes 54), sete triggers habilitados, perfil rac_runtime aplicado e usuario de teste sem login; SELECT schema e historico EF permitido, UPDATE ImprovementDecisions e CREATE TABLE negados. DBCC CHECKDB aprovado, contagens Orders 4->4 e TestnetOrders 0->0, banco temporario removido (DB_ID NULL).
- Ensaio nao comprova cold start da API atualizada nem substitui autorizacao de migrations no banco RAC_Isolated, ainda nao executadas. SQL/TLS operacional permanece inativo. Nenhuma ordem financeira emitida.

## Cutover controlado SQL TLS e confianca na API - 2026-12-21
- Operador autorizou explicitamente provisionar identidade SQL, TLS e reiniciar somente SQL/API com backup e rollback, SEM migrations operacionais nem ordens financeiras. Declarou que conseguiu fazer login normalmente apos a migracao anterior das chaves; persistencia autenticada depois das recriacoes posteriores ainda nao homologada.
- ACL de %LOCALAPPDATA%/RAC-Isolated/compose.env corrigida: removida a ACE CodexSandboxUsers (arquivo com DACL protegida e apenas usuario, SYSTEM, Administradores); a pasta antiga ainda herda permissoes e o verificador conservador nao a aprova. Nova copia em %LOCALAPPDATA%/RAC-Isolated/secure-compose-env/compose.env com arquivo/pasta protegidos, hash SHA-256 identico e Compose completo validado; usada no cutover. Registro de ACL anterior preservado localmente. Nenhum conteudo de segredo exportado ao Git.
- Backup imediatamente anterior ao TLS: RAC-RAC_Isolated-20261221-182312-3d7da463e37a49f8952c0e453e41fbb6.bak.enc (41017408 bytes, SHA-256 EC372B161BDE29EDA5DC0C64815D9D640AFA9AA5AD308346964163F12496D8BC), VERIFYONLY aprovado, retencao 3650 dias apenas nessa execucao. Restore drill da mesma copia: CHECKSUM, CHECKDB, 54 tabelas, Orders 4, TestnetOrders 0, temporario removido (DB_ID NULL), processo 14476 exit 0.
- Material SQL TLS previamente preparado validado com OpenSSL (CA, CN/SAN sql e validade ate dezembro de 2027), server.key 0600 UID 10001 no volume dedicado. Compose candidate preservou a imagem, ambiente, rede e volume rac-isolated_isolated-sql e adicionou mounts readonly para certificado e mssql.conf (forceencryption=1, TLS1.2). Cutover processo 18372 exit 0: SQL 2115b5de6314 -> d1170ef0217e, healthy; API healthy, oito outros containers com IDs preservados, flags financeiras false. Consulta real sys.dm_exec_connections.encrypt_option=TRUE com sqlcmd -N.
- Ensaio SqlClient na rede operacional (processo 15000 exit 0): cliente sem CA rejeitado; com trust bundle validado conectou e confirmou encrypt_option TRUE, sem iniciar workers. Nenhum segredo de conexao exibido. TLS forcado no SQL nao substitui a identidade SQL dedicada.
- Primeiro cutover da API com TrustServerCertificate=False (processo 28636) retornou healthy, mas foi detectado durante verificacao complementar que Compose herdado do SQL omitiu overlays especificos da API: a imagem era rac-isolated-api de digest diferente e o volume DP criptografado nao estava montado. NAO considerar esse estado homologado. Corrigido no processo 10844 usando a lista COMPLETA de overlays da API original mais dp-activated, sql-tls-proposed e api-verified-sql-tls: imagem rac-isolated-api:validated-30d8e9a, digest sha256:1ab07043a5b8a32ca3f9fbfcc6d68ac71be38583821fc1550b77ce7b8aa6ddc7, volume DP rac-isolated_api-dpkeys-encrypted-37640362ecf8 restaurado, SSL_CERT_FILE e TrustServerCertificate=False ativos, redes e matriz de pesquisa preservadas, SQL nao recriado, oito outros containers preservados.
- Validacao operacional final (processo 35092 exit 0): 9 containers, API/SQL healthy, chave DP XML cifrada, rede SQL TLS ativa, /api/auth/me e /api/state 401 anonimo, SIMULACAO_LOCAL, realOrdersEnabled=false, testnetOrderEnabled=false. Novo tools/Test-RacStage02Operational.ps1 testado positivo (34644 exit 0) e negativo com volume DP deliberadamente incorreto (35224 exit 0; rejeicao comprovada). Uso requer ExpectedApiImage, ExpectedKeyVolume, ExpectedSqlTlsVolume, ProtectedComposeEnv; nao imprime credenciais nem altera servicos.
- Overlay local TLS SQL: %LOCALAPPDATA%/RAC-Isolated/sql-protected-e0fbbdc80724/compose.sql-tls-proposed.yaml; overlay trust API: mesma pasta/compose.api-verified-sql-tls.yaml; DP: %LOCALAPPDATA%/RAC-Isolated/dp-protected-37640362ecf8/compose.dp-activated.yaml. Recriacoes futuras NAO devem usar somente os labels do SQL como lista da API. Sempre combinar cinco overlays originais (full, api.keys, api.egress-existing, agents.paper, compose.release-844ea88) e estes tres overlays de seguranca, com variaveis RAC_METRICS_DIR e RAC_GABRIEL_MATRIX_PATH corretas. Nao armazenar os segredos/overlays locais no Git. Um arquivo preliminar compose.sql-tls-activated.yaml sem ACL de leitura ficou INATIVO apos erro de preparo; a versao funcional e compose.sql-tls-proposed.yaml.
- PENDENCIAS: no RAC_Isolated persistem 11 migrations historicas necessarias para quatro tabelas append-only e para a identidade rac_runtime; por proibicao expressa de migrations operacionais, nenhuma foi aplicada. A API ainda usa sa (agora via TLS com CA validada) e nao habilitou Rac:Sql:RequireProtectedRuntime; identidade dedicada so pode ser provisionada apos mudanca de schema autorizada. Tambem pendentes teste autenticado de sessao apos nova recreacao, evidencias de alertas externos, execucao natural do scheduler, renovacao/custodia independente do certificado, RPO/RTO e aceite formal. Nao marcar Etapa 02 como concluida nem declarar prontidao para dinheiro real.

## Cutover autorizado do runtime SQL dedicado - 2026-12-22
- Apos autorizacao especifica das 11 migrations, backup criptografado e restore drill aprovados (19336); script idempotente regenerado com SHA-256 1398730E8EA6E6E1475FDAFA6AFA4C4182725E8A4AA380319AD5E719D0A6E1BB e ensaiado duas vezes (18216). Backup quiescente SHA-256 96EB6ADBCF0A2B5A81A9B370BFE17A69F43D9BDFC184CE71799783B72A70554B. Aplicacao operacional 36132 exit 0: 65 tabelas, CHECKDB aprovado, Orders=4, TestnetOrders=0.
- Perfil rac_runtime aplicado (7084), login rac_api_runtime provisionado (23628); teste de permissoes corrigido (31776): membro runtime, sem sysadmin, sem UPDATE de auditoria ou CREATE TABLE. Probe SqlClient operacional 6732 exit 0 com TLS confiavel e arquivo protegido.
- Cutover exclusivo API 2436 exit 0, PROTECTED_RUNTIME_ACTIVATED; mesma imagem, gate RequireProtectedRuntime=true, conexao direta vazia, segredo montado readonly, DP criptografado preservado. Auditoria 17072: oito sessoes runtime com encrypt_option TRUE, uma sessao administrativa da consulta, nove containers ativos, Orders=4, TestnetOrders=0, endpoints anonimos 401.
- ACL dos dois arquivos runtime aprovada (33232). Verificador operacional atualizado para segredo readonly e conversao de caminho Docker Desktop para Windows; reteste 17328 exit 0, RAC_STAGE02_OPERATIONAL_SECURITY_OK, flags financeiras false. Preservar tambem o overlay local compose.runtime.yaml na lista completa de overlays da API; nao versionar segredos locais.
- Permanecem pendentes sessao autenticada apos cutover, alertas externos, execucao natural do scheduler, renovacao/custodia de certificados, RPO/RTO e aceite formal. Copia offsite deferida para simulacao local. Nao encerrar 02.17 integralmente nem habilitar ordens reais.

## Backup agendado e recuperacao - 2026-12-22
- Execucao manual pelo Agendador Windows: RAC-SQL-Backup-Daily e RAC-SQL-Backup-Monitor, processo 26980, ambos LastTaskResult=0. Restore drill 24016 aprovado, 65 tabelas, Orders=4, TestnetOrders=0, banco temporario removido.
- Reconsulta 2080 confirmou ambos os resultados 0 e proximos disparos naturais em 23/12/2026 as 02:00 e 02:30. Disparo natural ainda nao comprovado; RPO/RTO integral e demais gates permanecem abertos. Sem ordens reais.

## Ensaio de renovacao TLS - 2026-12-22
- Processo 32500: certificado SQL operacional valido ate 21/12/2027, cadeia e hostname sql aprovados, validade superior a 30 dias.
- Processo 27124: emissao de dois certificados sinteticos distintos pela mesma CA sintetica, verificacao de cadeia e hostname, validade minima de 30 dias e limpeza do diretorio temporario aprovadas. SYNTHETIC_RENEWAL_OK e SYNTHETIC_CLEANUP_OK.
- Ensaio criptografico apenas; troca operacional, teste de reconexao e rollback e custodia independente permanecem pendentes. Nenhum certificado operacional alterado.

## Reconexao e rollback TLS isolados - 2026-12-22
- Processo 24808, exit 0, 52.27s: RENEWED_SQL_RECONNECT_OK, SQL_CERT_ROLLBACK_OK, RAC_SQLCLIENT_UNTRUSTED_CA_REJECTED, RAC_SQLCLIENT_EXCESS_PRIVILEGE_REJECTED, DISPOSABLE_CLEANUP_COMPLETED e TLS_DRILL_OK.
- Ensaio em SQL descartavel com CA sintetica e cliente RAC real. Troca operacional e custodia independente nao comprovadas. Nenhuma ordem real.

## Medicao local de recuperacao - 2026-12-22
- Processo 4300, exit 0: backup criptografado de 09:37, idade do arquivo 1.088 h, restauracao com verificacao e limpeza 6.402 s, SQL RESTORE 2.107 s, 65 tabelas, Orders=4, TestnetOrders=0, DB_ID temporario NULL. RESTORE_DRILL_OK. Nove containers ativos, API/SQL/Web saudaveis.
- Valores abaixo dos alvos propostos de 24 h e 60 min apenas para idade do arquivo e rotina local de restore. Nao comprovam RPO efetivo por checkpoint, RTO integral de servicos, perda do host ou aceite humano. Gate permanece aberto.

## Regressao de recuperacao e seguranca - 2026-12-22
- Processo 11012, exit 0, 26.42s: nove testes aprovados, zero falhas e zero ignorados (PersistentEngineRiskRecoveryTests, PaperLockedRecoveryIsolationTests, RacSafetyMonitoringRecoveryTests, PaperStopRecoveryTests).
- RAC_STAGE02_OPERATIONAL_SECURITY_OK: verificador operacional aprovado apos regressao. Ensaios de recuperacao em LocalDB descartavel, sem interrupcao operacional. RTO integral e perda do host permanecem sem comprovacao.

## Recuperacao sintetica de chaves - 2026-12-22
- Processo 29388, exit 0, 63.02s: SYNTHETIC_KEY_RECOVERY_OK, WRONG_PASSWORD_REJECTED, OVERWRITE_REJECTED, SYNTHETIC_CLEANUP_OK. Exportacao e restauracao com perfis temporarios, verificacao SHA256 de arquivo sintetico, sem alteracao de chaves operacionais.
- Custodia independente e recuperacao em outro host ainda pendentes.

## Rejeicao de adulteracao criptografica - 2026-12-22
- Processo 35196, exit 0, 61.96s: REJECTED_header, REJECTED_kdf, REJECTED_truncated, REJECTED_cipher, REJECTED_tag, SYNTHETIC_TAMPER_CLEANUP_OK. Cinco casos negativos aprovados, sem criacao de chave de destino ou alteracao operacional.

## Disparo natural e restore do backup agendado - 2026-12-23
- Verificacao somente leitura: RAC-SQL-Backup-Daily iniciou 02:00:01 e RAC-SQL-Backup-Monitor 02:30:01 (UTC-04), LastTaskResult=0 em ambos; proximos disparos 24/12 nos horarios originais. Nenhum disparo manual ou mudanca de agendamento.
- Backup cifrado de 02:00:05, 55730240 bytes: SHA-256 recalculado igual ao sidecar; SUCCESS nos logs de backup/monitor para o mesmo artefato e HMAC_AND_AES_DECRYPTION confirmado.
- Restore drill do arquivo produzido naturalmente (processo 8980): RESTORE VERIFYONLY CHECKSUM, RESTORE 36906 paginas em 3,345 s, DBCC CHECKDB aprovado, 65 tabelas, Orders=4 historicas, TestnetOrders=0, banco descartavel removido (DB_ID NULL), RESTORE_DRILL_OK e exit 0. Rotina completa de restore local 7,877 s. API apos teste ok, SIMULACAO_LOCAL, realOrdersEnabled=false e testnetOrderEnabled=false. Nenhuma ordem ou alteracao no banco original.
- Fechada a pendencia de disparo natural e recuperabilidade local deste backup. Duracao do restore SQL nao comprova RTO integral de API/Web/Worker; seguem pendentes RPO efetivo em incidente, perda de host, custodia/renovacao independente, sessao autenticada apos cutover, destinatario externo e aceite formal. Sem marcacao de homologacao integral.

## Regressao de objetivos e monitoramento - 2026-12-23
- Processo 25344, exit 0: 31 testes aprovados, zero falhas e zero ignorados, 31 s de testes (RacRecoveryObjectiveAssessmentTests, RacBackupMonitorTests, RacBackupPreflightTests). Compilacao aprovada com dois avisos em testes de outras etapas. Evidencia de regressao isolada, sem homologacao operacional de RTO/RPO, custodia ou sessao autenticada.

## Regressao de checkpoint e autenticacao - 2026-12-23
- Processo 27812, exit 0: nove testes aprovados, zero falhas e zero ignorados, 12 s de testes (RacCheckpointRecoveryDrillSqlTests, AuthenticationModelTests, RacDataProtectionTests). Nao comprova sessao operacional apos reinicio nem RTO integral.

## Regressao HTTP de sessoes - 2026-12-23
- Processo 17860, exit 0: tres testes aprovados, zero falhas e zero ignorados, 15 s (RacLogoutSessionHttpTests, RacPasswordSessionHttpTests, RacAuthorizationFallbackHttpTests). Evidencia isolada, sem homologacao de sessao operacional apos cutover.

## Revalidacao operacional somente leitura - 2026-12-23 09:29 UTC-04

- RAC_STAGE02_OPERATIONAL_SECURITY_OK reexecutado; 9 containers ativos, SQL/API/Web healthy, DataProtection cifrado, segredo readonly, TLS, ACL e API anonima 401 conforme verificador anterior. Health SIMULACAO_LOCAL e ambas flags false. Scheduler natural 02:00:01/02:30:01 exit0. SQL: 4/4 sessoes da identidade runtime criptografadas, role rac_runtime vinculada, 49 migrations, ultima 20261220142713, 64 tabelas schema rac (+ EF history), 14 triggers append-only habilitados.
- Perfil v2: apenas 15/20 tabelas protegidas presentes; nove migrations posteriores no checkout atual. P1 concreto: EXECUTE AS USER runtime e HAS_PERMS_BY_NAME confirmam SELECT=1 INSERT=1 UPDATE=1 DELETE=1 em rac.AgentMessages; zero ACL explicitas UPDATE/DELETE de role/usuario, uma membership runtime, nenhum role pai. ImprovementDecisions UPDATE=0 e CREATE TABLE=0. Codigo pinado da imagem 30d8e9a auditado: leituras/INSERT, nenhuma mutacao de mensagens identificada. Nao ha evidencia de adulteracao. Correcao pontual de menor privilegio requer autorizacao operacional, transacao/rollback e validacao; perfil v2 integral ainda demanda migrations/implantacao separadas.
- Alertmanager operacional ativo, config readonly coincide com default do repositorio: um receptor local, zero email/webhook/Slack/Telegram, SMTP nao configurado. Nenhuma entrega externa comprovada; destino e credencial local dependem de configuracao autorizada. Nao enviar alertas nem ler arquivos de credenciais. Sessao real apos cutover, custodia/offsite e aceite independente continuam pendentes.

## Correcao operacional pontual de ACL autorizada - 2026-12-23 09:34 UTC-04

- Coordenador autorizou exclusivamente restringir UPDATE/DELETE de rac.AgentMessages no RAC_Isolated, sem apagar dados, migrations, restart ou ordens. Guard confirmou host, DB, tabela com sete colunas exatas, role/usuario exclusivos, zero ACL explicitas anteriores afetadas, API/SQL IDs originais e health seguro.
- Transacao SQL (PID2880, log stage02-agentmessages-acl-20261223.log) baseline SELECT/INSERT/UPDATE/DELETE=1/1/1/1. DENY UPDATE,DELETE no objeto para rac_runtime e DENY UPDATE por cada uma das sete colunas, seguindo contrato v2 sem aplicar restante do perfil. EXECUTE AS USER Runtime revalidou 1/1/0/0 e 7/7 colunas negadas antes do COMMIT; SQL_EXIT=0. Pos-commit consulta independente 1/1/0/0, sete colunas negadas. API/SQL IDs preservados, health SIMULACAO_LOCAL flags real/Testnet false. Nenhum DML, alteracao de schema, restart ou deploy.
- Reversibilidade: antes nao havia ACL de objeto/coluna UPDATE/DELETE para role/usuario; em caso de regressao, revisar e remover exclusivamente denies introduzidos por esta transacao mediante procedimento operacional autorizado, mantendo grants de schema originais e verificando health. Nao relaxar sem evidencia.
- P1 pontual encerrado operacionalmente neste escopo. Nao equivale ao perfil v2 integral, ainda com 5 objetos ausentes e 9 migrations posteriores; alertas externos, sessao autenticada pos-cutover, custodia independente/host e aceite formal pendentes. Nenhuma marcacao integral de homologacao.

## Consolidacao de evidencias e criterios remanescentes - 2026-12-24

Etapa 02.17 permanece parcial. Os registros abaixo separam alvos e escopos; nao substituem a homologacao independente.

| Criterio / alvo | Estado verificavel | Evidencia e limite |
| --- | --- | --- |
| RAC_Isolated, seguranca local | Comprovado no escopo instalado | TLS, runtime dedicado, ACL P1 e agendador natural registrados acima; sessao apos restart confirmada pelo proprietario em [ensaio separado](ETAPA-02-17-REINICIO-API-SESSAO.md). |
| Composicao descartavel, baseline 38 | Recuperacao tecnica aprovada | [Ensaio de composicao](ETAPA-02-17-RECUPERACAO-COMPOSICAO-ISOLADA.md): RPO sintetico 2,462979 s e RTO 85,267 s ate amostra PAPER; atividade do Worker principal nao observada, sem prova de perda total do host ou de autenticacao real. |
| Copia natural SQL Server 2022, baseline 49 ate 59 | Aprovada | [Oito recibos, rollback, DBCC e limpeza](ETAPA-02-17-UPGRADE-COPIA-BACKUP-59-PLANO.md); banco e nove servicos originais preservados. |
| LocalDB de desenvolvimento RAC | 62/62 migrations aplicadas | [Validacao LocalDB](ETAPA-13-04-06-LOCALDB-ACL-62.md); alvo distinto, nao equivale ao RAC_Isolated nem ao upgrade da copia SQL2022. |
| Copia natural SQL2022, baseline 49 ate 62 | Aprovada em 25/12 | [Ensaio autorizado, oito recibos, rollback, DBCC e limpeza](ETAPA-02-17-UPGRADE-COPIA-BACKUP-62-PLANO.md); 13 migrations, 17 tabelas novas, banco/backup originais preservados. Nao equivale a upgrade operacional do RAC_Isolated. |
| Recuperacao em host independente e custodia | Adiadas pelo proprietario em 25/12; nao comprovadas | Copia offsite deferida para simulacao local em 22/12; ferramentas existentes Copy-RacBackupOffsite.ps1, Export-RacBackupRecovery.ps1 e Restore-RacBackupRecovery.ps1 conferidas em main, blobs iguais aos commits 713a539/32a99a9. Nenhum destino independente consultado, configurado ou usado. |
| Alerta externo | Adiado pelo proprietario em 25/12; nao comprovado | [Entrega sintetica interna](ETAPA-02-17-ENTREGA-ALERTA-SINTETICA.md) firing/resolved aprovada, sem destinatario externo real. |
| Upgrade operacional atual e aceite | Pendentes | Exigem aprovacao especifica, perfil e esquema compativeis, backup/rollback e verificacao autenticada do ambiente alvo; aceite humano formal nao registrado. |

Nao confundir a medicao de checkpoint sintetico ou restauracao SQL com RPO/RTO integral de incidente. Para encerramento integral, registrar recuperacao independente quando aplicavel, autenticacao API/Web e Worker principal em escopo nao financeiro, recibo de alerta no destinatario aprovado e aceite formal. Nenhuma ordem real ou Testnet autorizada.

## Atualizacao operacional 26/12/2026 (UTC-04)
Os registros anteriores de pendencia do upgrade sao historicos. O banco original RAC_Isolated foi migrado de 49 a 62, 13/13 batches, com backup novo protegido/restaurado, DBCC, seis digests, commit, validacao pos-commit e MULTI_USER. API e Web candidatas retomadas com health seguro e 401 anonimo. 02.17 local verificada neste escopo; acesso normal apos atualizacao confirmado pelo proprietario as 20h22, sem especificar novo login ou continuidade de sessao. Homologacao integral da Etapa 02, alerta externo, recuperacao/custodia independente, RPO/RTO integral, fluxo independente de novo login/logout e aceite formal permanecem pendentes/adiados. [Evidencia completa](ETAPA-02-17-CUTOVER-OPERACIONAL-62-EVIDENCIAS.md).
