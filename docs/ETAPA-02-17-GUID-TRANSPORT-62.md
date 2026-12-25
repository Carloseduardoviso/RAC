# Etapa 02.17 - transporte transacional e recibos em fixture GUID LocalDB (62)

Incremento de desenvolvimento em worktree destacada, apos contrato inerte de recibos 7d73e81. Nao oferece seletor operacional, nem altera o runner SQL2022 de copia natural ja aprovado.

## Escopo

- Comando puro: --verify-guid-transport-guards.
- Comando exclusivamente de fixture descartavel: --verify-guid-transport-62 --confirm-localdb-guid. Exige Windows DESKTOP-MI73RHO, cwd Stage02-OperationalReceiptGuard, cria nome RAC_Transport62_<GUID> interno aleatorio em (localdb)\MSSQLLocalDB com Integrated Security, pooling false. Nao aceita alvo, SQL, segredo, connection string, acesso a backup natural ou configuracao operacional do chamador. DB master usado apenas para criar/limpar GUID proprio com prova de identidade/owner. Nenhuma mudanca ao RAC/RAC_Isolated, Docker, deployment ou ordens.
- Sintetico: EF migra baseline49 no GUID, papel legado e usuario rac_api_runtime WITHOUT LOGIN somente neste banco. Verifica 49 IDs, 65 tabelas, v2 rejeitado no baseline; usa ForwardPlan.Create(62) (artefato e role exatos) e mesmo RacSqlRuntimePermissionProbe real no contexto de usuario fixture, sem credencial operacional. O novo codigo nao altera o contrato dos comandos antigos nem o plano offline.
- Aplica os 13 batches revisados sob transacao TSQL externa, XACT_ABORT ON, applock exclusivo de escopo de transacao, mesmo DB ID/sessao/owner e historico apos cada batch; role v2 exato, recibos reais de estado antes de rollback deliberado e antes de commit. A posse do applock garante coordenacao do proprio fixture, nao prova ausencia de escritores externos operacionais.
- Reusa o bloco estatico extraAcl do modulo de copia natural, sem mudar os guards originais. Raw SHA do checkout 62A30BBF8F752A338F71D9D338BAD3DA197684A2578F1283AEEC41B55979F089; fonte do probe SHA432671EB142BB5F629E9A0760B7600655B38E9E43200D606E8779838C989BBAB. PID9072 comparou modulo raw anterior 7287C... (c1d3d16) vs checkout 62A30...: mesma Git blob a67e6853ca519c1a8f808050c3e04b7dae088e2f e texto identico sob normalizacao EOL. Pin novo e **raw exato**, sem bypass normalizado ou alternativa. Extrator exige ancora unica e nenhum metacomando/interpolacao; bloco ja verifica FK/indices/CHECK/rowversion/triggers/ACL efetivas do objeto/coluna no mesmo SQL.
- Recibos de fases BASELINE, BEFORE_ROLLBACK, AFTER_ROLLBACK, BEFORE_COMMIT, AFTER_COMMIT: IDs, contagens, digest de history, inventario, contagens canonicas das tabelas antigas excl. history, objetos novos vazios (17), ACL logica, ACL fora do papel, memberships e schema logico, prova real de probe e metadados ACL, transacao/lock. Antes de commit, validar reapply contra prova rollback; se falhar rollback e nao confirmar. O digest de contagens nao prova igualdade de valores. Schema logico inclui colunas/defaults/computed/indexes/FK/checks/triggers; nao e prova total de schema/data/custodia.
- Apos commit somente GUID descartavel, revalida os recibos, DBCC, remove exclusivamente o banco GUID de propriedade comprovada. Falha de identidade deixa cleanup bloqueado, nunca derruba outras conexoes/bancos. Nenhuma alegacao de readiness operacional ou homologacao externa.

## Evidencia de desenvolvimento

RED PID22732: restore cache-only exit0, compilacao esperada exit1 por tipos receipt ausentes (CS0246), zero avisos. Implementacao C# compilou no PID34824 sem avisos, mas pin cru do modulo original rejeitou checkout CRLF (probe cru inalterado). Diagnostico PIDs10840/9072 demonstrou Git blob identica e EOL; corrigido pin exato do checkout. GREEN PID20692: build Release -m:2, 45 guardas puros novos aprovados (receipts ficticios, extracao/dependencias fixadas), regressao do tool 38+30 guardas antigos aprovados, ambos exit0, GREEN_DONE=1. Sem SQL/backup/Docker no preparo.

Execucao do fixture real LocalDB ainda depende de janela exclusiva, recurso >=8 GiB RAM e CPU<80% duas amostras, sem outros SQL/builds, autorizacao do coordenador. Nao equivale a migracao operacional; coletores operacionais, backup fresco e restaure prova, staging/rehearsal imagens e corte ainda precisam implementacao, revisao e verificacao. A homologacao da etapa 02 permanece parcial.


### Correção de observação do lock (SQL3918)

- Primeiro ensaio sintético GUID, run 60479fb6771b4eb280d45c9ddde208a8, encerrou com SQL3918, fase SYNTHETIC_LEGACY_ROLE, linha 1; success=False, cleanup=True; verificação independente confirmou ausência da cópia e preservação do RAC de desenvolvimento.
- A fase anterior incluía Capture BASELINE, cuja leitura incondicional de APPLOCK_MODE com proprietário Transaction fora de transação é incompatível com SQL3918 (Microsoft SQL Server errors 3000–3999). A fase BASELINE_CAPTURE agora é distinta.
- Observação corrigida: fases ociosas exigem @@TRANCOUNT=0 e XACT_STATE()=0, não consultam APPLOCK_MODE; fases anteriores ao rollback/commit exigem exatamente uma transação íntegra e o lock Exclusive, sem aceitar ausência/nesting/estado condenado/fase desconhecida.
- RED: PID11420, CS0117 esperado (helper ausente), 1 erro e 0 avisos; GREEN: PID25932, build Release 0 erros/avisos, 57 guards GUID (12 novos), 38 guards forward e 30 guards private-copy aprovados. DLL SHA256 F01D32A3ECFF81372042198BBEA74EC404C91CB36836DA606C4A85C96DEC9444.
- Não houve nova execução SQL nesta correção. Replay GUID real, sob autorização e recursos adequados, permanece pendente; nenhuma alteração operacional aplicada.
