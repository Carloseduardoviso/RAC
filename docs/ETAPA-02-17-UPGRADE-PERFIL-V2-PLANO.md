# Etapa 02.17 - Plano de upgrade SQL runtime v2 (somente preparo isolado)

Base read-only do repo em 12ba97cf9a376f40042c20472562d2ace61ef013, 58 MigrationAttributes. Inventario operacional previamente verificado pelo coordenador: RAC_Isolated possui 49 migrations ate 20261220142713_OrganizationHumanApprovalDeclarations; 15/20 objetos protegidos v2 presentes. AgentMessages ja corrigida separadamente com autorizacao e verificada no perfil atual. Nao foi lida/restaurada nenhuma base operacional nem credencial neste incremento. Nao confundir esta preparacao com homologacao de runtime atual.

## Inventario fixado

- Baseline 49 IDs SHA256 500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB.
- Forward 9 IDs SHA256 A88EFA300D6B479F21CF85E46131675F631A01016689AC500F01A99F62880BA5.
- All 58 IDs SHA256 43456C89676063332C102469268F8CBBADC371C761E80EAB899A8520BD98D010.
- Perfil v2 deploy/sql/runtime-role.sql SHA256 251CF75DBFD728DBD82425902D5ACDFEEE6693AB7341334B935E895D3EE719EF.

Forward:
1. 20261222132256_RacUserSessions - sessao RAC nova, FK usuario (cascade apenas da tabela nova), indice.
2. 20261222181839_OrganizationLeadershipDemandEvidence - evidencia append-only + trigger.
3. 20261222182415_OrganizationDepartmentRegistry - departamentos/atribuições/eventos, trigger append-only.
4. 20261222184309_OrganizationTrainingAssessmentAudit - auditoria treinamento append-only.
5. 20261222192054_OrganizationLeadershipProposalEvidence - evidencia proposta append-only.
6. 20261222192847_BrokerAccountMetadata - cadastro/metadados e eventos, trigger identidade/auditoria (evento sem INSERT direto runtime).
7. 20261222195000_AgentEventOutboxCheckpoint - dbo.RacAgentEventOutboxCheckpoint, fora role rac, sem producer habilitado.
8. 20261222200000_InstrumentArchive - rac_catalog.InstrumentRevisions, schema fora role rac, sem backfill/grant.
9. 20261223030000_BrainDepartmentGraphReceipt - recibo grafo, FK departamento.

Up auditado somente CreateTable/CreateIndex/EnsureSchema + sete SqlOperations fixadas por SHA normalizado (DDL/trigger revisados); nenhuma DropTable/AlterColumn/Rename/SQL externo/backfill/destructive DDL. Down intencionalmente nao executado. Catalog history owner endpoint usa a mesma conexao configurada, portanto permanece indisponivel sem permissao separadamente homologada; nao conceder SELECT/INSERT amplo em rac_catalog para fechar falsa homologacao. Outbox dbo sem permisos runtime. API protected runtime exige v2 probe completo antes da inicializacao; imagem operacional historica e nova fonte nao equivalentes, portanto validacao previa obrigatoria antes restart/deploy.

## Proposta de prova tecnica, executada exclusivamente em LocalDB descartavel

CLI separado RAC.RuntimeUpgradePlan referencia apenas Infrastructure, nao registrado como runtime nem na solution. Policy MasterArchitectureGuard e Known fixtures classificam explicitamente. Default PLAN_ONLY retorna2, sem conectar. --verify-guards offline; --generate-forward produz um artefato SQL forward non-idempotente fixado pelo inventario e allowlist, SET session sete opcoes + XACT_ABORT, sem SQLCMD meta/use/DDL destrutivo. Exige artefato exato hash re-gerado para --verify-disposable-upgrade --confirm-localdb-guid. Sem parametro de conexao/DB externo, somente (localdb)\MSSQLLocalDB e banco RAC_UPGRADE_DRILL_GUID novo, ID/marker, nenhum dado real. Geracao usa model/assembly pinned sem abrir conexao (endpoint dummy loopback:1).
- Baseline sintético via IMigrator.MigrateAsync(target 49) em GUID vazio, valida lista exata history e 12 tabelas novas ausentes. Cria role legado sintético rac_runtime (grant schema rac e history read-only, AgentMessages DENY, sem copiar ACL/credenciais reais); v2 probe rejeita esquema parcial.
- Uma conexao admin e transacao externa TSQL: aplica cada batch GO completo (9), EF nested BEGIN/COMMIT nao pode escapar: @@TRANCOUNT=1 e XACT_STATE=1 depois cada batch. Role v2 mesma transacao/savepoint, verifica 58 IDs, 12 objetos novos, probe como usuario ficticio WITHOUT LOGIN, no rights rac_catalog/dbo outbox, sessions CRUD sem DDL. Inject rollback antes commit: verificar history49, novos objetos ausentes e hash ACL role identico. Reaplicar, commit somente fixture e revalidar 58/history/probe. Cleanup rollback/drop identidades exatas GUID, sem SINGLE_USER/kill/prune.
- Testar v2 existing append-only coverage e architecture graph; TLS isolado anterior permanece evidencia, nao prova TLS atual. Requer slot guard CPU/RAM e autorizacao do coordenador antes build/SQL. Ensaio sintetico executado conforme evidencias abaixo.

## Procedimento operacional futuro (pendente de decisao explicita de Carlos)

1. Revalidar main/artefato SHA, exact live migration IDs e schema protegido (read-only metadados, sem dados); confirmar a baseline real e compatibilidade binario API. Se drift ou schema/role inesperado, parar. Validar restore recente de backup por ferramenta protegida (somente prova descartavel autorizada), medir janela/rollback, custodia externa ainda independente.
2. Aprovar janela de manutencao, pausar/reter apenas servicos RAC que escrevem no DB, preservar flags REAL/TESTNET false, confirmar ausencia de transacoes/locks inesperados e integridade. Backup pre-upgrade completo criptografado+checksum com restore comprovado; nenhum export de dados sem autorizacao.
3. DBA aplica somente artifact forward revisado + role v2 na mesma conexao/transacao externa, precondicoes history49 e schema da baseline, admin separado do runtime, SET options e XACT_ABORT, runtime account nao recebe DDL. Antes COMMIT validar 58 history/objetos/triggers habilitados e ACLs efetivas v2, sem grants extra; se falha ROLLBACK tudo. Nao usar Down ou alterar risco/ordens. Rollback depois COMMIT somente restauração do backup pre-upgrade verificado mediante decisao (eventuais transacoes posteriores precisam tratamento).
4. Autorizar separadamente API build/version/configuration, runtime protected TLS probe, readiness/API restart e login funcional (user-owned session; nunca solicitar senha/token). Verificar health SQL/API/Web e worker/flags false, identificar se rollout atual necessita outros componentes, monitorar logs sanitizados. API-only restart pendente de auth session ja discutida, nao mesclar autorizacoes de schema/servico. Custodia independente, RPO/RTO host e operacao corrente nao homologadas por este plano.

## Estado

TDD RED observado com stub de plano sem implementacao; build Release GREEN 0 avisos/0 erros. 12 guards iniciais aprovados. Depois RED especifico de drift de coluna (stub de digest aceitou mutacao) e GREEN 13/13 com pin exato adicional. Regressao de arquitetura/inventario/grafo 43/43, 0 falhas, 0 ignorados; a primeira rodada detectou quatro contagens de 14 projetos obsoletas, corrigidas para 15 com o CLI standalone. As duas advertencias de compilacao em testes preexistentes nao pertencem a este incremento. Artefato forward original de 9 batches validado SHA256 A2E54F3E674378F44C22B716EC9A19FA26597B3E7D2446D5064D6F345C0222B9; o gerador agora exige este hash alem do inventario de IDs e operacoes. O digest do SQL permanece byte-identico ao ensaiado, sem nova execucao de banco.

Ensaio LocalDB descartavel GUID 03ce487a47fb489ea52299cdce597b9b:
- BASELINE_HISTORY=49 NEW_OBJECTS=0
- BASELINE_PROFILE_V2_REJECTED=true
- ROLLBACK_HISTORY=49 NEW_OBJECTS=0 ACL_UNCHANGED=true
- COMMIT_HISTORY=58 FORWARD=9 PROFILE_V2=true CATALOG_OUTBOX_DENIED=true SESSION_CRUD=true
- FIXTURE_END success=True cleanup=True LocalDbOnly=true, exit 0.

Executado apenas em LocalDB Windows integrado, GUID sintetico vazio, dados e role ficticios. A verificacao inclui 12 objetos novos, 9 batches, probe runtime real sem DDL, rollback antes commit e ACL identica. Nenhuma migration, restore, restart, backup ou alteracao no RAC operacional. Sem acesso a credenciais. Não comprova dados existentes, volume/capacidade, compatibilidade da imagem operacional, upgrade TLS operacional, custodia independente ou homologacao integral.

A reproducao requer checkout detached chamado Stage02-ForwardUpgrade, codigo e role SQL fixados; restaurar pacotes do cache local, build Release, executar CLI --verify-guards e --generate-forward. Nunca usar o SQL diretamente em operacao com base apenas neste ensaio. O arquivo gerado nao e versionado, o SHA e codigo de reproducao sao versionados. Qualquer drift requer nova revisao; --verify-disposable-upgrade --confirm-localdb-guid somente com autorizacao e guard de recursos.

## Regressao apos integracao na main

Patch 730c026 integrado exatamente em dd04281; cronograma 9535950. Regressao Release no checkout principal PID23864: MasterArchitectureGuardTests, MasterDeclaredDependencyInventoryTests, MasterProjectGraphTests, 43/43 aprovados, zero falhas/skip, 1m01s, DOTNET_EXIT=0 (stage-main-upgrade-architecture-20261223.log). Dois avisos preexistentes nos testes adjacentes. Sem novo ensaio SQL, acesso a backup operacional ou alteracao de ambiente.
