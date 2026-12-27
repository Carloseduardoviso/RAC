# Etapa 02.17 - exclusividade SQL: evidencias e bloqueio

## Escopo

26/12/2026. Ensaios em LocalDB GUID descartavel e SQL Server 2022
em container GUID efemero, sem rede, portas ou montagens. O banco operacional
RAC_Isolated nao foi alterado. Nao equivalem a homologacao de corte.

## Evidencias

- LocalDB: preflight recusou escritor concorrente confirmado; tentativa direta
  ALTER DATABASE SET SINGLE_USER WITH NO_WAIT por sessao administrativa
  retornou SqlException -2. Resultado inconclusivo; timeout nao e recusa SQL
  nativa aprovada. Fixture removida e RAC preservado.
- SQL Server 2022, imagem fixada
  sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f.
  v5, SHA256 85403D30CD6CDB8F01C1D42E25C53B19DCD975EB5F05D5310DE1AE6DDD20799E.
  Duas amostras RAM 10627420/10647340 KiB, CPU 14/19, heavy0.
  Prontidao TCP loopback confirmada e transacao concorrente observada.
  NO_WAIT: timeout=true, elapsed 6328 ms, sem numero nativo, sqlcmd exit 0.
  Depois, rollback do concorrente, modo MULTI_USER e valor baseline foram
  verificados pelo script. No teste positivo, SINGLE_USER confirmado,
  segundo cliente exit 1 com mensagem de login, sem numero nativo.
  Proprietario permaneceu SINGLE_USER, concluiu DML controlado, liberou
  MULTI_USER, e valor final de fixture conferido. Nao atribuir codigo
  924/4060 sem evidencia.
- Resultado global exit 3, NEGATIVE=False, POSITIVE=False; cleanup=true,
  RAC_SAME=true, remaining=0. Nove servicos RAC preservados;
  health SIMULACAO_LOCAL, ordens reais e Testnet false.

## Consequencias e proximo passo

Nao aumentar timeout ou converter falha de transporte em aprovacao.
Manter preflight de ausencia de outros escritores, locks e transacoes,
e bloquear corte frente a qualquer timeout ou estado ambíguo.
Se necessario, ensaio novo com Microsoft.Data.SqlClient e telemetria
de erros numericos, somente em destino descartavel auditado, preservando
identidade e guardas; nao repetir sqlcmd sem nova hipotese.
Inventario preliminar identificou API (Worker e monitor PAPER no mesmo
processo), Web/proxy, SQL e cinco servicos de observabilidade; tarefas
RAC-Continuous-Ollama, RAC-Reviewed-Code-Executor, RAC-SQL-Backup-Daily,
RAC-SQL-Backup-Monitor e RAC-Isolated-ContainerMetrics (desabilitada).
Inventario nao prova ausencia de escritores. A quiescencia deve ser
comprovada durante janela aprovada, com conexoes e tarefas verificadas.
Candidatas 62/62 ja aprovadas em startup isolado conforme documento
ETAPA-02-17-STARTUP-CANDIDATO-62-EVIDENCIAS.md. Migração 49->62 operacional,
rollback da janela e homologacao externa continuam pendentes.

## Validacao de pins das candidatas

26/12 19h05: migrations do plano ba40a88 identicas no Git ao source candidato 9792436; metadata IDs, UID1654, linux/amd64 e revision conferidos nas duas imagens. Contrato inerte separa a fonte historica do plano e a candidata; exige IDs reais do ensaio aprovado. RED recusou CandidateSourceCommit, GREEN 116/116 guardas puros (5 novas negativas). Sem autorizacao de corte ou mutacao do banco. Leitura do RAC_Isolated: 49 migrations, ONLINE/MULTI_USER, auto stats async desligado, tres sessoes rac_api_runtime, zero transacoes abertas no instante observado. Nao constitui quiescencia. Coordenador autorizou aplicar migrations, ainda dependente de backup, exclusividade e procedimento aprovado.

## Prova nativa Microsoft.Data.SqlClient - 26/12 19h09

Probe 6.1.1, publish 52 arquivos, manifesto SHA256
9B2F2F6D4CC37090F760D3DC70C7CB5B366D670B725962EFF9054D698D4A0679.
DLL 9B1533F731CC93D3F8C21F2DEAFDE22107E224B2E3778CB5D69234E00A16A614.
9 classificacoes puras aprovadas. SQL Server 2022 descartavel sem rede;
cliente Linux em namespace de rede do SQL descartavel, sem host ports,
sem bind/volumes, UID1654, cap-drop ALL, senha sintetica. Primeira
tentativa de criacao bloqueada por template Docker len(null), recurso
exato removido sem iniciar. Segunda tentativa usou verificacao JSON dos
campos nulos e terminou com cleanup verdadeiro, RAC_SAME verdadeiro,
restantes 0, exit3. Provas: preflight identificou escritor concorrente e
recusou; ALTER direta NO_WAIT concorrente retornou -2 (timeout), dado
baseline preservado; apos liberar concorrente, SINGLE_USER adquirido,
segundo cliente recusado com codigos **4060, 18456**, sessao proprietaria
preservada; rollback, commit controlado e liberacao MULTI_USER confirmados.
Nao declarar aprovado o criterio negativo nativo da prova anterior.
Nao repetir este caso; o procedimento deve recusar concorrencia ANTES
do ALTER e abortar qualquer resultado ambíguo. Nenhuma migracao real.

## Baseline operacional somente leitura - 26/12

- RAC_Isolated: 49 migrations, SHA
  500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB,
  65 tabelas incluindo historico. Runtime mapeado ao login rac_api_runtime
  habilitado e membro de rac_runtime (1). Trustworthy e chaining desligados,
  auto stats async desligado; ONLINE/MULTI_USER. Service Broker habilitado,
  nenhuma fila/servico de usuario, conversa ou transmissao. Esta configuracao
  difere da copia restaurada com broker desabilitado: preservar o estado
  original, nao desabilitar nem inferir que a copia substitui o alvo.
- Tres sessoes runtime presentes, zero transacoes abertas no instante de
  leitura, nao quiescencia. Revisar tarefas agendadas antes da janela.
- API rollback image sha256:1ab07043a5b8a32ca3f9fbfcc6d68ac71be38583821fc1550b77ce7b8aa6ddc7,
  Web rollback sha256:0e1e0095bb5a72054dd2a88bf0e9c35e0c8be76f2f816e3d3b10f2f6690c9ff1.
  Tags antigas correspondem aos IDs. Cadeias Compose das instancias
  API (10 arquivos), Web (5) e SQL (3) existem, montagens de protecao
  esperadas observadas (3 API/2 SQL). Nao reproduzir Compose a partir
  da cadeia API para Web ou SQL. Nenhum conteudo de segredo exibido.
- Autorizacao de Carlos para todas as migrations (26/12 19h03).
  Antes do corte, falta coletor/runner operacional separado, verificacao
  exata da configuracao candidata e rollback, quiescencia, novo backup
  verificado/restaurado, recibos de integridade e ensaio integral do
  procedimento. Nao reutilizar flags ou recibos sinteticos como aceites.

## Atualizacao operacional 26/12/2026 (UTC-04)
Os registros anteriores de pendencia do upgrade sao historicos. O banco original RAC_Isolated foi migrado de 49 a 62, 13/13 batches, com backup novo protegido/restaurado, DBCC, seis digests, commit, validacao pos-commit e MULTI_USER. API e Web candidatas retomadas com health seguro e 401 anonimo. 02.17 local verificada neste escopo; acesso normal apos atualizacao confirmado pelo proprietario as 20h22, sem especificar novo login ou continuidade de sessao. Homologacao integral da Etapa 02, alerta externo, recuperacao/custodia independente, RPO/RTO integral, fluxo independente de novo login/logout e aceite formal permanecem pendentes/adiados. [Evidencia completa](ETAPA-02-17-CUTOVER-OPERACIONAL-62-EVIDENCIAS.md).
