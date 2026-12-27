# Etapa 02.17 - plano SQL operacional 49 -> 62 revisavel

Escopo: geracao pura em tools/RacOperationalSql62Plan.psm1. Nenhuma conexao, Docker,
escrita, credencial ou executor operacional. Recibo declarativo nao e autorizacao
nem prova; fixture separada nao prova o corte operacional. Os artefatos SQL originais,
guards de copia GUID e transporte LocalDB nao foram alterados.

## Procedimento gerado

- Valida contrato preflight existente, alvo exato RAC_Isolated, database_id e GUID,
  fonte/IDs de imagens e 13 batches/role/probe/extra ACL pelos SHA fixados.
  O coletor de digests em SQL retorna somente hex SHA-256, nenhum DML de tabela
  de usuario; chamadas devem ser vinculadas a sessao/alvo pelo controlador.
- A ordem Acquire exige MULTI_USER, baseline 49/65, Broker habilitado e vazio,
  login runtime mapeado e sem privilegios de servidor extra, PAPER parado e
  travado, Testnet desligada, janela UTC de backup verificado. Antes do ALTER,
  bloqueia sessao/request/lock/transacao concorrente e obtem applock fixo.
  Sem KILL, ROLLBACK IMMEDIATE ou conversao de timeout em sucesso.
- SINGLE_USER WITH NO_WAIT, owner em tabela temporaria pelo GUID/DB_ID/SPID/run,
  applock fixo de sessao; todas fases revalidam owner/ausencia de concorrentes.
  Timeout/estado ambiguo exige reter fechamento e diagnostico, nao retry cego.
- Baseline coleta 6 digests: contagem de todas as tabelas antigas sem history,
  ACL completa, ACL externa a role runtime, memberships, schema inventariado,
  e digest de linhas financeiras em ordem de chave primaria dentro do SQL.
  Formato exclusivo deste coletor (JSON canonico UTF-16+SHA), nao misturar com
  hashes de outros coletores. Backup restaurado deve produzir todos os digests.
- Transacao externa XACT_ABORT ON, applock transacional; 13 batches imutaveis
  em ordem, check @@TRANCOUNT=1/XACT_STATE=1 e prefixo history exato apos cada.
  Aplica role e probe v2 imutaveis; predicados de metadata e ACL da copia
  (somente bloco neutro fixado, nao guard/SQL de mapeamento).
- Precommit verifica 62 history/82 tabelas, 17 objetos esperados vazios,
  contagens originais, membership/ACL externa/financeiro e flags conservados.
  Revalida frescor do backup. Salva digests precommit, COMMIT em fase separada
  com checks repetidos. Postcommit compara todos digests ao precommit e DBCC;
  release MULTI_USER somente apos prova 62 ou rollback 49.
- Rollback transacional preserva baseline e exige DBCC; pre-DDL recovery
  separada permite provar 49 inalterado e liberar apenas na mesma sessao.
  Se sessao perdida/commit desconhecido ou prova falhar, nao reiniciar
  API antiga nem restaurar WITH REPLACE sem plano revisado.
- Controlador futuro deve autenticar target/backup/recibos, autenticar cadeia
  Compose por servico, manter escritores fechados, verificar recursos, entregar
  SQL em uma unica sessao por rodada, verificar resultados exatos e todos erros
  inclusive timeout, e classificar o resultado antes de reiniciar servicos.
  Nenhum seletor de execucao operacional foi adicionado.

## Teste

Test-RacOperationalSql62Plan.ps1: RED por ausencia do modulo, GREEN 26 guardas
puros. Test-RacOperationalSql62Fixture.ps1: modo padrao inerte, dupla confirmacao,
checkout/host/pinos, container+volume GUID separados sem rede/portas/binds,
nega ID SQL operacional, compara RAC original antes/depois. Fonte historica
criptografada 23/12 ja autorizada, fixture recuperada em servidor descartavel
com nome RAC_Isolated apenas nesse container; login sintetico secreto gerado no
SQL, Broker vazio, backup novo da fixture COPY_ONLY/CHECKSUM, roundtrip criptografado
e restauracao verificada, compara seis digests antes de rollback 49 e commit 62.
O teste nao exporta recibo como operacional nem habilita ordens.
Validacao de engine pendente ate execucao revisada; nao declarar etapa homologada.

### Ensaio descartável 26/12: ecf9052f8fc24e4eb04b8c4547a801f0

As duas janelas de recursos foram aprovadas; SQL pronto na primeira tentativa (6542 ms).
O adaptador DPAPI/AES/HMAC somente leitura autenticou e decifrou a cópia histórica,
sem alterar ACL/chave de origem. RESTORE VERIFYONLY/CHECKSUM, restauração e DBCC
na instância descartável aprovados. SID de runtime remapeado e Broker habilitado
somente na fixture. Ensaio interrompido antes de backup novo, digest comprovado e
DDL, na fase FIXTURE_BASELINE_DIGESTS, por RuntimeException; causa SQL ainda não
comprovada. Cleanup=True, originalBackupUnchanged=True,
originalIdsAndHealthUnchanged=True, cleanupBlocks vazio, exit 1.

Separadas as fases de leitura e parsing de identidade/digests, com códigos
52102 (identidade/config), 52112 (sessão concorrente), 52113 (Broker não vazio),
52114 (PAPER), 52115 (Testnet). Predicados originais preservados. O diagnóstico
numérico de erro nativo usa canal host e não desaparece em atribuição capturada;
nenhuma linha bruta SQL é exposta. Dez testes puros de transporte simulado e
parser aprovados. A causa não foi presumida; requer novo ensaio autorizado.
Nenhuma migração operacional aplicada.

Validação diagnóstica no SQL Server original, sem quiescência e somente SELECT/
tabelas temporárias de sessão: coletor original retornou erro nativo 52003,
zero digests. SELECT literal comprovou JSON escalar vazio NULL (estático e
sp_executesql), não array vazio; JSON de uma linha aprovado. Contagem agregada
dos 18 objetos financeiros: zero tabelas/PK ausentes, cinco vazias.
O gerador agora comprova COUNT_BIG de cada tabela e exige igualdade à coleta
de contagens da mesma sessão; somente zero permite NULL ou [] convertido em [].
Com linhas, exige array JSON válido e OPENJSON COUNT_BIG idêntico, sem aceitar
NULL/vazio/contradição. Mesma função aplicada baseline/cópia, precommit,
postcommit e rollback. 30 testes puros do plano; 14/14 casos sintéticos do
fragmento SQL em variáveis/tabela temporária, zero alterações persistentes.
Não foi homologada uma baseline operacional, pois a origem não estava quiescida.

Coletor corrigido no original, somente SELECT/tabelas temporárias em sessão,
retornou SQL exit 0, seis digests válidos, zero linhas extras e nenhum erro.
A leitura ocorreu sem quiescência: não constitui baseline operacional.

Tentativas 08905a389d964d57af6adfc87443e18d e 884a339de68746ff95f152e98efe123e
recusadas no preflight de recursos, antes de criar qualquer container, volume
ou diretório. Memória/CPU acima do mínimo/abaixo do máximo, ACTION=0; no segundo
ensaio conjunto de candidatos ociosos cresceu 5→7. Os dois novos MSBuild eram
filhos do Visual Studio (IDE), não de execução fixture. Nenhum processo parado.
Os nove serviços originais e flags seguras foram observados novamente; nenhum
recurso descartável restante. O campo originalIdsAndHealthUnchanged=False no
preflight recusado significa que o snapshot inicial não existia, não alteração
observada.

Adicionada espera pré-recurso limitada a 90 s, reset completo da janela quando
o guard original recusa uma amostra. Exige novo conjunto de três amostras
consecutivas e mesmo limite 8 GiB/CPU<80/ACTION=0/delta ocioso<=0,1; não aceita
janela expirada nem erro desconhecido. Guard e segundo guard pós-startup
inalterados. Oito testes puros aprovados. Nenhum processo encerrado.

### Ensaio descartável integral aprovado

Run 6ae3aa38d1e94a98b8f303d1853eb1b8, sessão 58933, pin de código aacd8b1,
launcher B439B1590906D00F0A96791EF2E6A1AC7165A6618A8C3184E9B3103DCDFD77D6.
Duas janelas aprovadas de primeira, ACTION=0, sete workers ociosos estáveis,
RAM >=9.8 milhões KiB, CPU 7–38. SQL_READY tentativa 1, 6440 ms.
Backup histórico autenticado e decifrado sem alterar chave/ACL original,
RESTORE checksum e DBCC aprovados. Identidade fixture/role/Broker e seis
digests aprovados. Fresh fixture COPY_ONLY/CHECKSUM/VERIFYONLY, criptografia e
roundtrip, restauração separada e DBCC, seis digests idênticos:
RAC_COPY_FRESH_BACKUP_VERIFIED, RAC_COPY_FRESH_RESTORE_DBCC_OK,
RAC_FIXTURE_FRESH_BACKUP_ROUNDTRIP_AND_6_DIGESTS_OK.

Round rollback: RAC_OPERATIONAL_EXCLUSIVE_OWNER_OK, BASELINE_49_OK,
BATCH_1_OK a BATCH_13_OK, PRECOMMIT_62_OK, ROLLBACK_49_OK (duas provas),
MULTI_USER_OK. Round commit: EXCLUSIVE_OWNER_OK, BASELINE_49_OK, BATCH_1_OK
a BATCH_13_OK, PRECOMMIT_62_OK (duas provas), COMMIT_62_OK,
POSTCOMMIT_62_OK (duas provas), MULTI_USER_OK.
RAC_OPERATIONAL_SQL_SYNTHETIC_FIXTURE_49_TO_62_OK; exit 0, success=True,
cleanup=True, originalBackupUnchanged=True, originalIdsAndHealthUnchanged=True,
cleanupBlocks vazio. O banco e os nove serviços originais foram preservados.

Aprova a mecânica do SQL transacional e da recuperação em fixture privada, não
aplicação operacional. Não houve parada de serviços, migração, alteração de
Broker/ACL/login ou ordem no original. A mudança operacional ainda requer
quiescência real, backup novo e restauração comprovada, observação de sessão/
locks e candidato/rollback sob janela controlada e recibos reais.

### Controlador operacional separado (preparado, não executado)

Invoke-RacOperationalCutover62.ps1: PLAN_ONLY padrão, Preflight somente leitura,
ExecuteSql exige confirmação de manutenção, hash do controlador, SQL ID exato
e RunId GUID. Pinos separados da configuração efetiva API/Web/SQL (cadeias
10/5/3 e hash de serviço, tags antigas/candidatas, candidate image-only).
Preflight Compose comprovado em leitura: três serviços e duas candidatas.
Guard e transportes da fixture são extraídos de AST fixada; nenhuma função de
mapeamento sintético de runtime foi reutilizada. Parada graciosa de apenas
Web/API com Docker --time -1, observador cliente 60 s, sem KILL; se pendência,
não reiniciar até prova. Tarefas RAC inventariadas/revalidadas, nenhuma
desabilitada. DB identity, segurança e zero sessões/locks antes de backup.

Backup novo em arquivo GUID, COPY_ONLY/CHECKSUM/VERIFYONLY, chmod 600 e SHA,
DPAPI/AES/HMAC somente leitura em helper operacional separado, roundtrip e
restauração em SQL2022 GUID descartável sem rede/portas, DBCC e seis digests
iguais. Retém backup criptografado e recibos ACL restrita da janela, remove
somente plaintext próprio após prova. Baseline original revalidada antes de
plano e 13 batches em sessão única, commit e postcommit com release. Recibo
transaction-launch antes de chamar SQL, commit-result após marcadores exatos.
Falha/ambiguidade mantém writers fechados, sem RESTORE REPLACE, sem reinício
automático; sucesso mantém writers fechados para fase candidata revisada.
Não equiparar PlanOnly ou leitura a aplicação operacional. 13 testes puros
do plano/negações aprovados. Recuperação/reinício dependem de prova e revisão.

Preflight real não mutante do controlador (session 25542): exit 0,
OPERATIONAL_PREFLIGHT_READ_ONLY_OK, ACTION0, RAM 10.57m KiB, CPU11/19/0,
seis workers estáveis; writersHeld=False, commitVerified=False,
restoreProofResourcesGone=True, protectedBackupDirectoryRetained=False.

Invoke-RacOperationalResume62.ps1: PLAN_ONLY padrão, execução separada com
pin/RunId/SQL ID/confirm explícitos. RecoverOriginal49 exige 49/65/hash,
ONLINE/MULTI_USER, DBCC, flags, nenhuma concorrência; compara seis digests se
baseline capturada, recusa commit. Caminho parcial antes de intenção SQL:
API original ainda executando, saúde/49/DBCC/ausência de conexão desconhecida
ou stop pendente, inicia só Web se parado. StartCandidate62 exige recibos
protegidos baseline/preflight/launch/commit, backup criptografado SHA idêntico,
62/82/hash, DBCC, identidade e digests order/membership/external ACL iguais.
Compose separado por serviço, comparação config image-only e tag->ID, API
antes de Web, --no-deps --no-build --pull never, config hash fixado.
Health e flags seguras, GET /api/auth/me 401, contagens ordem antes/depois
e sete serviços com identidade/timestamp original exatos. 11 testes puros.
GET read-only nos dois containers originais: health 200 flags seguras,
auth/me 401, exit0. Nenhuma execução de retomada ou alteração operacional.

## Atualizacao operacional 26/12/2026 (UTC-04)
Os registros anteriores de pendencia do upgrade sao historicos. O banco original RAC_Isolated foi migrado de 49 a 62, 13/13 batches, com backup novo protegido/restaurado, DBCC, seis digests, commit, validacao pos-commit e MULTI_USER. API e Web candidatas retomadas com health seguro e 401 anonimo. 02.17 local verificada neste escopo; acesso normal apos atualizacao confirmado pelo proprietario as 20h22, sem especificar novo login ou continuidade de sessao. Homologacao integral da Etapa 02, alerta externo, recuperacao/custodia independente, RPO/RTO integral, fluxo independente de novo login/logout e aceite formal permanecem pendentes/adiados. [Evidencia completa](ETAPA-02-17-CUTOVER-OPERACIONAL-62-EVIDENCIAS.md).
