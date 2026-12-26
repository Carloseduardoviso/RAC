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
