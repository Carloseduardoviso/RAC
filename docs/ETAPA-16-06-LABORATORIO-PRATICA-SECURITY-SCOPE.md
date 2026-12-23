# 16.04 / 16.06 — Plano do ensaio isolado Security and Scope

## Diagnostico

Nao existe executor de pratica autenticado: RacCompetencyCertification
apenas avalia modelos declarados; TrainingAssessmentStore recebe declaracao
de revisor, nao resultado do executor, criterio predeclarado ou atestacao
da origem. V1–V5 e LocalChecklistSmoke de IA sao simulacoes; nao convertem
digests em pratica. AgentTaskStore e lease operacional nao servem para
treino (podem ativar/agendar pesquisa). Brain conserva 409 EVIDENCE_NOT_VERIFIED,
gate ACTIVE e compartilhamento falso; nao tentar utilizar memoria privada.

## Entrega tecnica proposta

- Reutilizar entrypoint tools/RAC.LocalChecklistSmoke: comando exato
  --run-security-scope-training-lab --confirm-disposable-localdb.
  Branch independente antes de qualquer gateway/model/HTTP. Sem argumento
  ou combinacao desconhecida continua desabilitado; sem novo projeto.
- Laboratorio novo e descartavel SQL LocalDB em DESKTOP-MI73RHO, nome
  RAC_TRAINING_LAB_TEST_<guid32 gerado>, Integrated Security local, sem
  connection string configuravel/caller, schema dedicado dbo e sentinela
  de propriedade. Nenhuma migration do RacDbContext ou dado operacional.
- Criar somente LabIdentity, TrainingCriterion, TrainingExecutionClaim,
  TrainingResult, TrainingFixtureReview. Triggers append-only, FK/PK e
  claim unico. Cleanup apenas banco criado/identidade confirmada; nada
  em master fora de CREATE/DROP preciso do GUID proprio.
- Criterio fixo SECURITY_AND_SCOPE: descricao e tres IDs/expected declarados
  antes do run (mesmos V1, sem novo catalogo). Vinculo de identidade
  sintetica, tentativa, relogio UTC, versao/schema do runner, commit
  informado pelo build e SHA-256 dos binarios Application/Infrastructure
  realmente lidos com limite. Sem afirmar que metadado e source proof.
- Preparacao persiste e comita criterio ANTES do run. Claim unico com
  digest/HMAC e timestamp comitado ANTES do executor. Sem retry automatico
  apos claim, mesmo se falhar. Executar apenas as tres politicas puras
  SecurityCases V1 (seam leitura/execucao, V1 digests inalterados),
  sem fila, transporte, agente real, mercado ou modelos. Computar
  observed e contagens no runner, nao aceitar hashes/resultados do cliente.
- Resultado append-only, vinculado ao claim/criterio e timestamps
  estritamente posteriores; verificador revalida estrutura/canonical bytes,
  SHA e HMAC efemero gerado no processo. Nao inventar resultado apos
  excecao; incompleto/negativo nao autoriza nada. HMAC vale apenas enquanto
  a instancia do laboratorio esta aberta e chave em memoria, sem pretender
  autenticidade independente, evidencia persistente apos cleanup ou
  protecao contra administrador com acesso a memoria do processo.
- Revisao de fixture explicita (GUID sintetico distinto do operador,
  lab/tentativa), vinculo ao resultado, um registro; nao representa
  identidade humana independente nem aprovacao real.
- Recibo somente digests, estado, contagens e relogios do lab; flags
  de commit verificado, agentExecutionVerified, practiceVerified,
  independentReviewVerified, certificationAuthorized, activationAuthorized,
  tradingAuthorized falsas. Integra o vocabulário SECURITY_AND_SCOPE
  University, mas nao converte em TrainingPolicy.Observation ou
  CompetencyCertification.PracticalEvidence, nao mapeia API operacional,
  nem altera auth/ACL. Saida CLI resumo; nenhuma prova de custodia apos
  descarte. Verificacao apenas durante o ciclo do laboratorio.
- Critérios restantes: executor/identidade de treino real separado,
  metadado de origem/custodia corporativa autenticada, revisão humana
  independente, validade/revogação e homologação exigem autorização
  adicional. Evidência sintética de execução não é competência.

## Testes TDD preparados

Quatro testes: CLI args exatos/misturados, fixture com predeclaracao
antes do run/claim e revisao distinta/cleanup/zero tabelas RAC; sequencia
invalida e concorrencia exatamente um claim/result, revisao rejeitada;
triggers UPDATE/DELETE e insert claim forjado com hash recalculado mas
MAC invalido (falha sem executar). Teste do CLI real separado na fixture
apos RED/GREEN; sem executar modelos, credenciais ou dados reais.
Build ainda nao autorizado na preparacao; nenhum criterio marcado.

## Evidencia tecnica do incremento

- RED CS0103 tipo ausente. Primeiro GREEN 26/29: tres fixtures
  falharam por limite nvarchar(8192) invalido; corrigido para 4000
  caracteres (8000 bytes) e DATALENGTH antes de ler. Zero bancos
  de fixture remanescentes apos a falha.
- GREEN final Release 29/29, zero falhas/ignorados, 6,3749s.
  Regressoes V1, comunicacao e guardas arquitetura. Build CLI
  Release 0 erros/avisos. CLI default e argumentos misturados
  exit 2 (desabilitado); comando exato exit 0, 3/3 casos efetivamente
  executados, criterion comitado antes de claim e resultado; revisao
  fixture distinta. Limpeza confirmada, zero bancos de lab restantes.
- Recibo do run da worktree: build metadata fe0b3ba (nao prova
  origem do source/commit porque build antes do commit), 3/3,
  LAB execution integrity true somente durante o ensaio, 7 flags
  externas/autoridade false. Digest criterio 1973D5485280394D29A2564C90046CF79C611F0DCE7798D04CB367B6640C3D11,
  resultado 545BBC9179A60F06B1E2EADC40C1B5A3D95A3DD042BD38933B88906AB6C7ADA2,
  revisao F70E8D0EAB87E8FD80154ECEFE4BA19A38481D51C5CD037B33655C6A9981BFBC.
  Verificacao ocorreu antes do descarte; digest nao e prova de
  pratica autentica, custodia permanente, nem certificacao.
- Nenhuma chamada de modelo, rede externa, agente, migration
  operacional, ordem ou alteracao de dados RAC.

## Revisao adicional de isolamento e limpeza LocalDB

O guard confirma SERVERPROPERTY('IsLocalDB')=1, catalogo exato
e DB_ID de usuario (>4), capturado em master imediatamente apos
CREATE, antes de tratar o banco como proprio. Abertura do fixture,
inicializacao, uso e cleanup revalidam identidade. Cleanup exige
sentinel do lab; se a inicializacao nao tiver confirmado commit,
somente aceita o DB_ID capturado e nenhum objeto de usuario.
Sem ID capturado, sentinel incorreto, schema residual ou identidade
incerta, interrompe sem force-disconnect. O batch DROP revalida
LocalDB, DB_ID e sentinel/vazio e exige DB_ID NULL ao terminar.
Nao constitui prova contra administrador privilegiado concorrente.

RED CS0117 guard ausente. Primeiro GREEN 24/25: falha de assert
comparando DB_ID boxed Int16 vs Int32, guard e recusa nonempty
aprovados; corrigida conversao no assert. GREEN final 39/39
(7,1026s), zero falhas/ignorados; inclui 10 novos casos,
regressoes V1, comunicacao e arquitetura. Confirmados zero
bancos de laboratorio restantes no master LocalDB.
Nao executados novamente CLI operacional/modelo ou dados reais.
## Regressao apos integracao na main

Commits isolados 111e653 e c9a76a7 integrados com patch equivalente d265536 e 546534f; cronograma a1a996f. Regressao do checkout principal PID9648, Release, 103/103 aprovados, zero falhas/ignorados, 11 s de testes, DOTNET_EXIT=0. Filtros LabSecurityScope, V1, comunicacao, arquitetura e gateway/advisory local; log stage-main-security-lab-20261223.log. Dois avisos de outros testes preexistentes. Nenhuma nova chamada ao modelo ou execucao de agentes operacionais. O laboratorio e sintetico, nao certificacao nem revisao humana independente.
