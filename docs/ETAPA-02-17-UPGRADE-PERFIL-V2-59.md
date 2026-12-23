# Etapa 02.17 - Versao explicita do plano forward SQL 49→59

A prova original do 49→58 permanece em ETAPA-02-17-UPGRADE-PERFIL-V2-PLANO.md e nao foi substituida. Esta extensao exige decisao operacional propria; qualquer autorizacao anterior limitada a 9 migrations nao autoriza 10.

Base principal 1880b12bfc81d0ed67a8e9de043fe874c458391d e cherry-pick isolado da entrega Stage15 320e545360be570d396046956750667206bae2d0 (checkout 0e540aa6af9d5e4d55bc4e01f1ad5ec2f789b255). Somente codigo/metadata e LocalDB descartavel; nenhuma leitura de dados reais, backup, operacao, migration/restart/deploy no RAC_Isolated.

## Novo inventario e restricoes

- Migration adicional 20261223143414_BrainLessonReferenceNomination: CREATE TABLE rac.BrainLessonReferenceNominations, FK restritas para CollectiveMemory e HumanScientificDecisions, unique MemoryId, constraints de digest/UTC, trigger INSTEAD OF UPDATE,DELETE. Nenhum DDL destrutivo/backfill.
- SQL raw hash normalizado: 0F1B4188AF6BD74D2D2632E0E4BBA11537F447D2FCC24D5AF7E26C5EF7A59DA4.
- Historico 49 inalterado, SHA256 500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB.
- Forward 10 IDs SHA256 E46357E5162690745D5623C914EC6B9AB5B52402902FCD92F1B70720802E6A45.
- All 59 IDs SHA256 7819F2B1FCD4137D0783571149386D9238BEE7D0DA056DB325BE4C2E0C931028.
- Perfil v2 inalterado SHA256 251CF75DBFD728DBD82425902D5ACDFEEE6693AB7341334B935E895D3EE719EF, descobre trigger append-only novo no schema rac; sem ampliar rac_catalog/dbo.
- Artefato historico 49→58, 9 batches, regenerado com assembly59 byte-identico A2E54F3E674378F44C22B716EC9A19FA26597B3E7D2446D5064D6F345C0222B9, prefixo exato do novo 49→59.
- Novo artefato 49→59, 10 batches, SHA256 4E3CCCD488972161A9DEC70D209AB13A7DA6D7F78B5BBE8FA6C95628BA4B33DC. Gerador exige hash exato, inventario e allowlist; alvo desconhecido 60, assembly com 60 migrations, artefato cruzado ou drift falham fechados.

## Evidencia tecnica

TDD RED explicito (59 nao implementado, exit nao-zero), build Release GREEN 0 avisos/0 erros, 22/22 guards incluindo troca indevida de alvo, inventario adicional/desconhecido, drift de coluna e prefixo historico. Default PLAN_ONLY exit2 sem conectar. Geracao offline 58 e 59 exit0.

Fixture LocalDB GUID 3b3dc0b378c7437591ee4211ae3d1b36, somente DB sintetico novo com marker/ID e role ficticia, sem login real:
- BASELINE_HISTORY=49 NEW_OBJECTS=0
- BASELINE_PROFILE_V2_REJECTED=true
- ROLLBACK_HISTORY=49 NEW_OBJECTS=0 ACL_UNCHANGED=true
- COMMIT_HISTORY=59 FORWARD=10 PROFILE_V2=true CATALOG_OUTBOX_DENIED=true SESSION_CRUD=true
- NOMINATION_TRIGGER_UPDATE_DELETE_ENABLED=true NOMINATION_RUNTIME_UPDATE_DELETE_DENIED=true
- FIXTURE_END success=True cleanup=True LocalDbOnly=true, exit0.

O teste verifica 13 objetos novos, inventario exato de migracoes, transacao externa preservada em 10 batches, rollback completo antes commit, reaplicacao/commit sintetico, probe real v2, trigger novo habilitado UPDATE+DELETE e permissions efetivas SELECT/INSERT permitidas, UPDATE/DELETE/ALTER negadas. Nao e prova de DML real, de upgrade de banco com dados, de TLS/restore/ACL operacionais, nem homologacao integral.

## Reproducao e fronteira operacional

CLI existing RAC.RuntimeUpgradePlan, sem novo projeto; --verify-guards offline. Antigos --generate-forward e --verify-disposable-upgrade --confirm-localdb-guid continuam explicitamente 58. Novo --generate-forward-59 gera somente o artefato exato na worktree Stage02-ForwardUpgrade59; --verify-disposable-upgrade-59 --confirm-localdb-guid exige o hash regenerated/pinned e permite somente LocalDB GUID sintético. Sem parametro de conexao arbitraria, sem alvo latest automatico. Arquivos SQL gerados nao versionados; codigo e SHA versionados.

O procedimento futuro requer snapshot atual verificado e autorizacao isolada da copia de backup, inventario operacional exato, classificacao da compatibilidade de imagens, backup/restore e janela de manutencao separados, autorizacao de 10 migrations (nao usar consentimento anterior de 9), verificacoes/rollback e restart exclusivamente apos aprovacao. Nenhuma ordem REAL ou TESTNET autorizada.
