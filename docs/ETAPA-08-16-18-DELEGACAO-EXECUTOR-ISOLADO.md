# Etapa 08.16.18 - Consumidor de revisao da delegacao SQL isolada

Base c05934b; DESKTOP-MI73RHO; mesma worktree isolada de delegacao, preservada e limpa no inicio. Complementa ETAPA-08-16-18-DELEGACAO-DIARIO-SQL-ISOLADO.md.

## Implementacao

- RacIsolatedDelegationReviewExecutor consome o diario existente: nenhuma rota, DI, worker, ordem, fila operacional, migration ou credencial real. O consumidor fixo verifica somente artefato sintetico, em UTF-8 estrito, limitado a 4096 bytes, e recomputa SHA-256; nao avalia qualidade cientifica, nao executa codigo externo e nao envia tarefa a agente real.
- Na mesma transacao serializable e applock exclusivo do diario, exige snapshot OWNER_APPROVED versao 4, prova exata de tarefa/escopo/digest, ator Rebeca exato e registro de fixture independente para as quatro credenciais GUID "Ana, Rebeca, Carlos e owner". Lease UTC precisa coincidir com a declaracao, cobrir a validade da prova, ainda estar vigente e nao ter revogacao. Identidade sinteticamente cadastrada nao e autenticacao real.
- Recibo singleton no catalogo dedicado, com GUID do run, ator, tarefa, escopo, digest/bytes, versao e instante: concorrentes sao serializados, replay exato nao executa novamente, outro run nao sobrescreve; so publica resultado apos commit. Revalida aprovacao, artefato, estado de credenciais e expiracao antes de devolver replay, sem reaproveitar permissao apos revogacao/veto. Falha de gravacao do head desfaz recibo na mesma transacao.
- As tabelas de credenciais e recibo existem apenas no DDL de fixture de teste; nenhuma mudanca de schema operacional. O registro nao tem grant, identidade externa, privilegio financeiro ou acesso a ordens. Exclusao/adulteracao privilegiada coordenada das tabelas nao e coberta por custodia independente.

## Limites

Persistencia/execucao exercitada em LocalDB de fixture, nao despacho operacional, aprovacao de acesso a memoria, autenticacao independente de ator, certificacao real, executor de producao ou continuidade operacional de backup/restore. IdentityVerified, GrantsPermission e TradingAuthorized sempre false. Etapa 08 e 08.16.18 continuam parciais.

## Evidencias

- Build Release do RAC.Tests oficial e referencias (8 projetos), cache ja restaurado/sem restore, serial m:1, nr:false, UseSharedCompilation=false. Zero erros, cinco avisos preexistentes CS8620/xUnit2031 em arquivos nao modificados.
- GREEN: 65/65 aprovados, 13 novos casos SQL + 52 regressoes (journal, motor em memoria, competencias, preflight), zero falhas/ignorados, TEST_EXIT=0, VSTest 18,4453 s, processo 100,79 s. Log temporario RAC-DelegationReview-c05934b.log.
- Casos: aprovacao e replay exato, outro run bloqueado, credencial errada/ausente/revogada (cada ator), artefato divergente/UTF16 invalido/limite bytes, veto/revogacao terminal, expiracao/clock regressivo, concorrencia entre consumidores e com revogacao, trigger de falha apos insert/rollback e corrupcao do recibo bloqueada.
- Planejador Ollama aguardado ate PROPOSAL_SAVED 14.07, pausa por marcador proprio somente apos salvar; tarefa executor Ready, modelo descarregado por autorizacao, RAM livre 12437768 KiB. Sem interrupcao de inferencia ativa.
- Cleanup LocalDB count-only: zero catalogos de fixture restantes. Suite integral nao executada.

## Continuidade de backup/restauracao em fixture - 28/12/2026

Base 106f8e6, worktree Stage08-DelegationBackup-106f8e6 no DESKTOP-MI73RHO. Foram adicionados quatro casos em RacIsolatedDelegationSqlJournalTests, sem alterar codigo de producao, DDL operacional, DI ou grants.

- Backup COPY_ONLY + CHECKSUM, VERIFYONLY, RESTORE com MOVE explicito para novo catalogo LocalDB GUID, DBCC CHECKDB e cleanup verificado. O teste exercita o consumidor real do diario e do recibo sobre o catalogo restaurado, sem substituir ou tocar o catalogo de origem.
- Replay do mesmo run recupera exatamente o recibo persistido; novo run bloqueado. Revogacao na copia nao altera a origem. Backups posteriores a revogacao/veto preservam decisao terminal e clock floor, recusando replay e relogio regressivo. Backup posterior a revogacao de credencial conserva o bloqueio exato. IdentityVerified, GrantsPermission e TradingAuthorized permanecem false.
- Guard RAM 15,92-15,97 GiB, CPU 11-26%, ACTION0, tarefas do planejador/executor Ready, modelo Ollama expirado naturalmente. Restore de oito projetos exclusivamente do cache local, NuGetAudit=false (nao auditoria de dependencias), exit0. Build Release serial m:1, nr:false, UseSharedCompilation=false, 86,46s, zero erros e cinco avisos preexistentes em arquivos nao modificados.
- Testes novos: 4/4 aprovados, zero falhas/ignorados, VSTest 13,4485s, FOCUSED_TEST_EXIT=0. Regressao das quatro classes RacIsolatedDelegationSqlJournalTests, RacIsolatedDelegationRehearsalTests, RacAgentCompetenciesTests e RacAgentDelegationPreflightTests: 69/69 distintos (inclui os quatro novos), zero falhas/ignorados, VSTest 13s, REGRESSION_TEST_EXIT=0. Suite integral nao executada neste incremento.
- Cleanup count-only: zero catalogos LocalDB RAC_DELEGATION_REHEARSAL_ e zero diretorios temporarios rac-delegation-restore-. RAM final 15,82 GiB; git diff --check aprovado; main original preservada durante os ensaios.

A continuidade aqui significa apenas restauracao do checkpoint sintetico verificado, com recibo, credenciais e estado terminal preservados no instante do backup. Nao comprova recuperacao de snapshot anterior a revogacao, custodia independente/offsite, autenticacao real, despacho de tarefa ou homologacao operacional. Etapa 08 e 08.16.18 continuam parciais. Nenhuma ordem financeira, alteracao de risco, migration operacional, operacao real/Testnet ou deploy.
