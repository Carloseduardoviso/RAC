# RAC - Etapa 23.24: abstencao de decisoes de pesquisa

Implementacao parcial: src/RAC.Application/ResearchDecisionAbstention.cs.
Testes: tests/RAC.Tests/ResearchDecisionAbstentionTests.cs.

A politica isolada reavalia a calibracao binaria, exige evidencias
independentes verificadas e revisao independente de risco, devolve motivos
de abstencao e nunca autoriza negociacao.

Validacao em 20/12/2026: dotnet test tests/RAC.Tests/RAC.Tests.csproj --filter
"FullyQualifiedName~ResearchDecisionAbstentionTests|FullyQualifiedName~ResearchForecastCalibrationTests" --no-restore
Resultado: 10 aprovados, 0 falhas, 0 ignorados.

Limites: os indicadores de evidencia e revisao sao fornecidos pelo chamador;
nao provam autenticidade nem independencia. Integracao ao fluxo decisorio,
persistencia de auditoria e homologacao independente permanecem pendentes.
Nenhuma ordem PAPER, Testnet ou REAL foi enviada. O checklist permanece aberto.

## Integracao consultiva
RacResearchPromotionGate.Evaluate agora exige dados de calibracao, baseline
predeclarado e revisoes independentes de evidencia e risco. Chamadas sem
esses dados sao bloqueadas por padrao. Testes com dados sinteticos nao
representam evidencias operacionais. Validacao direcionada: 18 aprovados,
0 falhas, 0 ignorados (calibracao, abstencao e gate de pesquisa).
O gate consultivo ainda nao possui chamador no fluxo operacional;
persistencia auditavel e homologacao humana pendentes.

## Auditoria offline executavel
Comando manual: dotnet run --project src/RAC.HistoryResearch -- --forecast-abstention-audit input.json new-report.json
Entrada JSON estrita: BaselineProbability e Observations (lista de ForecastIssuedUtc,
OutcomeObservedUtc, Probability, OutcomeOccurred, OutOfSample e SourceVerified).
Limites: 4 MiB e 10000 observacoes. Campos duplicados, ausentes ou extras sao rejeitados.
Relatorio inclui SHA-256 da entrada, data UTC, diagnostico de calibracao e motivos
de abstencao; flags de origem informadas no arquivo nao equivalem a verificacao
independente. A decisao offline permanece bloqueada. Codigo de retorno 0 significa
relatorio gravado, nao aprovacao. O arquivo de destino deve ser novo.
Testes: 27 aprovados, 0 falhas; build do CLI sem avisos/erros. Smoke test isolado
confirmou persistencia do relatorio, hash, recusa de sobrescrita e de autorizacao
forjada. O hash nao autentica a fonte nem torna o arquivo imutavel. Ainda falta
integracao com fonte verificada, registro operacional e homologacao independente.

## Verificacao offline por replay
Comando manual: dotnet run --project src/RAC.HistoryResearch -- --verify-forecast-abstention-audit input.json report.json
Recalcula a auditoria no instante UTC do relatorio e compara toda a estrutura
JSON, sem aceitar campos duplicados, data futura, hash divergente ou flags
de autorizacao adulteradas. Limite do relatorio: 64 KiB. Codigo 0 significa
consistencia offline, nao autenticacao. Codigo 3 indica falha. Nao altera arquivos.
37 testes direcionados aprovados, build do CLI sem erros/avisos; smoke test
confirmou replay valido, recusa de relatorio forjado e de entrada alterada.
Nao autentica origem, instante historico ou aprovacao humana; se ambos os
arquivos forem substituidos coerentemente, nao comprova cadeia de custodia.
A integracao operacional e homologacao independente continuam pendentes.

## Atestacao de origem offline
Comando: dotnet run --project src/RAC.HistoryResearch -- --verify-signed-forecast-audit input.json report.json public-key.der signature.bin independently-trusted-key-sha256
Chave publica SPKI DER (RSA 2048/3072/4096); assinatura binaria RSA-PSS SHA-256.
Payload binario: ASCII RAC-FORECAST-ABSTENTION-ATTESTATION-V1 seguido de byte
zero, SHA-256 dos bytes exatos da entrada e SHA-256 dos bytes exatos do relatorio.
O fingerprint SHA-256 da chave publica deve ser obtido por canal confiavel
independente dos arquivos recebidos. A verificacao exige assinatura e replay.
Nao gera nem armazena chaves privadas, nao aprova pesquisa ou negociacao.
46 testes direcionados aprovados e build sem erros/avisos. CLI rejeitou chave invalida.
Ainda faltam cadastro e revogacao de chaves confiaveis, cadeia de custodia,
fonte operacional verificada e aceite independente. Nenhuma chave real provisionada.

## Cadastro offline de fontes confiaveis
Comando: dotnet run --project src/RAC.HistoryResearch -- --verify-registered-forecast-audit input.json report.json registry.json signature.bin source-id independently-trusted-registry-sha256
Snapshot JSON com Schema RAC_RESEARCH_TRUSTED_REGISTRY_V1, IssuedUtc, ExpiresUtc
e Keys (SourceId, PublicKeySpkiBase64, ValidFromUtc, ValidUntilUtc, RevokedUtc).
Hash SHA-256 do snapshot deve ser fixado por canal independente e atualizado
pela autoridade responsavel. Validade maxima do snapshot: sete dias; 64 chaves.
Chave revogada nao e aceita nem para relatorio historico. A chave precisa estar
ativa tanto na avaliacao quanto na verificacao. Identificadores e chaves
duplicados, dados desconhecidos e snapshots expirados sao rejeitados.
59 testes direcionados aprovados e build sem erros/avisos; CLI rejeitou
cadastro malformado. Sem chaves operacionais provisionadas. O hash externo
nao resolve rollback de snapshots antigos ainda validos; falta distribuicao
autenticada e atualizacao/revogacao operacional com controle de versoes,
cadeia de custodia e aceite independente. Nenhum resultado autoriza negociacao.

## Controle de versao do cadastro
Comando: dotnet run --project src/RAC.HistoryResearch -- --verify-versioned-forecast-audit input.json report.json envelope.json signature.bin source-id trusted-envelope-sha256 checkpoint-version checkpoint-sha256 checkpoint-issued-utc
Envelope JSON: Schema RAC_RESEARCH_REGISTRY_ENVELOPE_V1, Version (inteiro positivo),
PreviousEnvelopeSha256 e RegistryBase64 (bytes exatos do snapshot).
Exige hash externo do envelope e checkpoint previamente confiavel; nao permite
bootstrap implicito. Aceita a mesma versao somente se o hash e instante coincidirem,
ou a sucessora imediata com hash do predecessor e emissao crescente.
Retorna proposta de NextCheckpoint se a estrutura do registro foi validada, mesmo
se a assinatura da evidencia falhar; isso permite registrar nova revogacao sem
autorizar a evidencia. Codigo 0 exige assinatura e replay validos.
70 testes direcionados aprovados, build sem avisos/erros e CLI rejeitou rollback.
Nao ha persistencia automatica do checkpoint, protecao da ancora contra alteracao,
distribuicao operacional de chaves ou cadeia de custodia persistente. O bloqueio
depende de checkpoint e hash atuais obtidos de fonte independente.

## Persistencia local autenticada de checkpoint
ResearchAbstentionCheckpointStore (Infrastructure) oferece inicializacao
explicita sem sobrescrita, leitura autenticada e verificacao/avanco sob trava
exclusiva entre escritores cooperativos. Formato binario: versao, SHA-256
do envelope, ticks UTC e HMAC-SHA256 com separador de dominio. Exige chave
dedicada de 32 bytes provisionada externamente, pasta local dedicada e
checkpoint minimo externo; nao cria chave nem pasta operacional.
Grava arquivo temporario com flush e move para o destino. Testes em pastas
temporarias confirmaram recusa de sobrescrita, adulteracao, chave incorreta,
rollback abaixo do piso externo e acesso concorrente, e avanco de versao
verificada mesmo quando assinatura da evidencia falha. 77 testes aprovados.
Limites: o componente nao configura ACL nem integra armazenamento de segredos.
Nao protege contra restauracao de estado autenticado acima de piso externo
desatualizado, nem contra comprometimento da chave ou do sistema de arquivos.
Integracao operacional, retencao de ancora independente e trilha de custodia
ainda pendentes. Nenhuma autorizacao financeira.

## Diario local de custodia das evidencias
ResearchAbstentionCustodyJournal (Infrastructure) inicializa explicitamente
sem sobrescrita, verifica o diario sob trava exclusiva e integra a validacao
do checkpoint. Registra hash SHA-256 de entrada, relatorio, envelope e
assinatura, fonte, resultado, motivo, instante UTC e checkpoint persistido.
Cada frame canonico autenticado por HMAC-SHA256 referencia o hash do frame
anterior. A verificacao exige ancora externa retida, rejeita truncamento abaixo
dessa ancora, adulteracao, chave incorreta e regressao do relogio.
Limites: 4096 registros, 8 MiB, chave dedicada separada da do checkpoint;
grava por arquivo temporario e substituicao. 83 testes direcionados aprovados,
incluindo registro de evidencia valida/rejeitada e deteccao de adulteracao.
A trilha nao e imutavel perante comprometimento da chave/arquivo, nem detecta
rollback acima de ancora externa desatualizada. O avanco de checkpoint e a
gravacao do diario nao formam uma transacao entre arquivos; falha de gravacao
nao retorna recibo, mas pode deixar checkpoint avancado. Falta reconciliacao
de falhas, provisionamento/retencao independentes, integracao operacional e
homologacao. Nenhuma chave real ou operacao financeira.

### Recuperacao da custodia (20/12/2026)

O diario persiste intencao autenticada por HMAC em dominio separado antes
do avanco do checkpoint. O bloqueio cobre a verificacao, a intencao,
o checkpoint e a gravacao do diario. Com intencao pendente, novas
verificacoes e leituras de cabeca sao rejeitadas ate recuperacao explicita.
A retomada compara o checkpoint autenticado com os estados anterior e
posterior: registra aborto sem autorizacao ou completa a entrada original,
sem duplicar entrada ja persistida. Divergencia ou adulteracao bloqueia a
recuperacao. 87 testes direcionados aprovados, incluindo interrupcoes
apos intencao, checkpoint e diario e alteracao da intencao autenticada.
Nao e transacao atomica entre arquivos; falha fisica, provisionamento e
retencao independente das chaves/ancoras, integracao operacional e aceite
independente continuam pendentes. Nenhuma operacao financeira autorizada.

### CLI offline de custodia (20/12/2026)

Comandos manuais no RAC.HistoryResearch:
- --forecast-custody-recover journal-dir journal-key-file checkpoint-dir checkpoint-key-file head-count head-sha256 checkpoint-version checkpoint-sha256 checkpoint-issued-utc
- --forecast-custody-record (mesmos argumentos) input.json report.json envelope.json signature.bin source-id trusted-envelope-sha256

Exige diario e checkpoint previamente inicializados, chaves HMAC binarias
independentes de 32 bytes provisionadas fora do repositorio, arquivos com
acesso restrito e ancoras retidas por canal independente. Data no formato O
(UTC). Candidatos e chaves nao sao fontes de confianca por si. Nao inicializa
nem recupera automaticamente ao registrar. Chaves nao sao exibidas; buffers
sao zerados ao finalizar. Saida JSON sempre TradingAuthorized=false.
Codigo 0 indica recuperacao/no-op ou verificacao consistente, 2 argumentos
invalidos, 3 falha ou evidencia rejeitada (pode ter recibo registrado).
95 testes direcionados aprovados; smoke test do despacho CLI confirmou
codigo 2 sem argumentos. Testes de recuperacao e registro assinado usaram
chaves sinteticas em diretorios temporarios. Nao houve provisionamento real,
integracao ao Worker/API, homologacao de falha fisica ou aceite independente.

### Consulta protegida de consistencia da custodia (20/12/2026)

GET /api/ana/research/custody-status exige RacRiskReviewer, no-store, sem
parametros de caminhos ou chaves no pedido. ResearchCustody:StatusEnabled
false por padrao. Configuracao do servidor: JournalDirectory,
CheckpointDirectory, JournalKeyFile, CheckpointKeyFile (caminhos absolutos),
HeadCount, HeadSha256, CheckpointVersion, CheckpointSha256 e
CheckpointIssuedUtc (UTC, formato O), com ancoras independentes.
A leitura conjunta usa as mesmas travas do escritor e compara a cabeca
autenticada do diario com a versao/hash do checkpoint atual. Sem registros,
nao comprova chave do diario (EMPTY_UNVERIFIED). Intencao pendente,
conflito, chave incorreta ou configuracao ausente retornam indisponibilidade
sem detalhes sensiveis. 200 apenas CONSISTENT; demais 503, sempre
TradingAuthorized=false. Nao recupera, registra ou envia ordens; arquivos
de trava podem ser criados, mas evidencias nao sao alteradas.
103 testes direcionados aprovados, incluindo HTTP local (401/403/200/405/503),
diario vazio, chaves incorretas, interrupcoes e perda de intencao simulada.
Ainda pendentes: chaves/ancoras reais independentes, fluxo Worker de
monitoramento, integracao operacional, resiliencia fisica e homologacao.
A consistencia local nao prova origem independente ou rollback acima de
ancoras desatualizadas.

### Worker consultivo de custodia (20/12/2026)

ResearchCustody:MonitorEnabled false por padrao; exige StatusEnabled=true
para registro explicito. MonitorIntervalSeconds 60 (limites 10-300).
Executa verificacoes sequenciais com TimeProvider/PeriodicTimer e publica
estado em memoria por GET /api/ana/research/custody-monitor, RacRiskReviewer,
no-store. 200 apenas CONSISTENT recente; 503 para indisponivel, vazio,
desativado, sem observacao, parado ou desatualizado. Contador de falhas
consecutivas saturado e logs de transicao por codigo fixo, sem segredos,
caminhos ou mensagens de excecao. Resultado invalida apos idade superior
a dois intervalos, regressao do relogio ou desativacao observada, exigindo
nova amostra. Nenhuma recuperacao automatica, alteracao de risco ou ordem.
109 testes direcionados aprovados, incluindo ciclo repetido, encerramento,
falhas e recuperacao explicita, expiracao da amostra, opt-in e HTTP local.
Snapshot e alertas de logs nao sao persistentes; entrega de alertas a agentes,
provisionamento independente, integracao operacional, falha fisica e aceite
independente permanecem pendentes. Nenhuma ativacao em producao.

### Historico operacional do monitor (20/12/2026)

ResearchCustody:HistoryEnabled false por padrao, opcao de inicializacao
do processo, exige MonitorEnabled e StatusEnabled. HistoryDirectory deve
ser caminho absoluto de diretorio local previamente existente e protegido
por ACL; nao e criado automaticamente. O Worker registra transicoes
normalizadas das amostras ativas, sem caminhos, chaves ou excecoes; o
estado repetido e deduplicado inclusive apos reinicio. Historico local
JSON canonico, 256 eventos retidos, 64 KiB, sequencia monotona, contador
de descartes, trava exclusiva e gravacao temporaria com flush/substituicao.
Arquivo invalido nao e sobrescrito. Falha de historico impede estado
CONSISTENT no monitor (HISTORY_UNAVAILABLE); nova amostra tenta gravar.
GET /api/ana/research/custody-history?limit=20 (1-100), RacRiskReviewer,
no-store, eventos recentes, retidos e descartados, TradingAuthorized=false.
116 testes direcionados aprovados, incluindo reinicio, retencao, corrupcao,
regressao de data, retry, opt-in e HTTP local. Historico nao e trilha
autenticada/imutavel, arquivo ausente inicia novo historico sem prova de
continuidade, nao registra todos os ciclos ou lifecycle desativado/parado.
Sem provisionamento real, garantia de falha fisica ou entrega de alertas
aos agentes; integracao operacional e aceite independente pendentes.

### Entrega consultiva de avisos aos agentes (20/12/2026)

ResearchCustody:AlertsEnabled false por padrao, exige StatusEnabled,
MonitorEnabled, HistoryEnabled, HistoryDirectory absoluto e AlertStreamId
GUID estavel provisionado pelo operador. Worker de entrega sequencial a cada
60 segundos; mensagens CustodyNotice com remetente de sistema
research-custody-monitor, destinatarios permitidos apenas ana e carlos,
TradingAuthorized=false, HumanReviewRequired=true. Nao impersona agentes,
nao constitui parecer financeiro, nao cria tarefas nem altera risco.
Identidades e correlacao derivadas de conteudo canonico e fluxo; persistencia
em AgentMessages existente sem migration. Cursor local travado e gravado
apos salvar em ambas as caixas. Retry apos entrega parcial utiliza IDs
deterministicos; lacuna de retencao, fluxo divergente ou ancora ausente
bloqueiam entrega em vez de ignorar eventos. Estado DISABLED nao gera aviso.
132 testes direcionados aprovados, incluindo comunicacao existente, rejeicao
de rota/identidade, retry parcial, cancelamento, lacunas, e SQL LocalDB
temporario criado via EnsureCreated e removido apos teste, com exatamente
duas mensagens sem duplicata e zero tarefas. Nao tocou banco operacional.
Entrega significa armazenamento na caixa, nao leitura ou confirmacao humana.
Cursor/historico locais nao sao autenticados; reconfiguracao e recuperacao
administrativa dependem de homologacao. Consumo pelos agentes, confirmacao
de leitura, chaves/ancoras independentes e aceite continuam pendentes.

### Recibo de leitura tecnica das caixas (20/12/2026)

ResearchCustody:ReceiptsEnabled false por padrao, exige cadeia de flags de
entrega ativa. Worker consulta ate 50 avisos pendentes por caixa (ana/carlos)
a cada 60 segundos. Leitura tecnica valida aviso original persistido,
identidade, destinatario e hash do conteudo. Recibo CustodyReceipt tem
remetente explicito research-custody-reader, destinatario da caixa, ID
deterministico, correlacao e instante real de processamento. Transacao
serializavel grava recibo em AgentMessages existente, sem migration.
Salvamento generico de recibos rejeitado; consulta verifica original e
recibo associado, rejeita conflito/adulteracao e data futura.
GET /api/ana/research/custody-receipt/{noticeId} protegido por RacRiskReviewer,
no-store, PENDING ou TECHNICALLY_READ, sem rotas de escrita. Sempre
HumanReviewRequired=true, TradingAuthorized=false. Recibo e processamento
automatico, nao leitura humana nem raciocinio/parecer independente de agente.
135 testes direcionados aprovados, incluindo SQL LocalDB temporario criado
e excluido sem migrations, tres recibos unicos, destinatario incorreto,
reinicio, tentativa de recibo generico e adulteracao detectada na consulta.
Metadados de autorizacao GET validados; sem homologacao HTTP em producao.
A fila usa correlacao de recibos existentes; adulteracao direta no banco
pode exigir auditoria da consulta individual. Revisao humana, tratamento
independente pelos agentes e homologacao operacional continuam pendentes.

### Conciliacao dos avisos na avaliacao consultiva de Ana (20/12/2026)

ResearchCustody:AdvisoryEnabled false por padrao; exige AnaAdvisory e
cadeia Status/Monitor/History/Alerts/Receipts, com AlertStreamId estavel.
Integra RacAnaRecentReview em ambos os caminhos (inclusive sem outros
relatorios). Le a amostra atual do monitor e a ultima transicao local;
consulta serializavel limitada a 256 avisos e 256 recibos da janela mais
a transicao atual, mesmo quando antiga mas com amostra atual fresca.
Exige par Ana/Carlos de conteudo identico, fluxo, identidade e sequencia
validos, recibos tecnicos vinculados e data coerente. Falta, conflito,
lacuna observavel, falha recente ou estado indisponivel causa
RISK_REVIEW_REQUIRED, com motivos fixos e IDs de evidencias validadas.
Recuperacao consistente nao apaga falhas ainda na janela; correspondencia
tecnica preserva status original sem upgrade e exige revisao humana.
Sem alteracao financeira, criacao de tarefas por aviso ou aprovacao.
150 testes direcionados aprovados (suite ampliada de advisory/registro),
incluindo LocalDB temporario criado/excluido sem migration, entrega parcial,
recibo ausente/adulterado, amostra desatualizada e recuperacao recente.
Consulta de janela nao constitui trilha historica integral ou resolucao
persistente de incidentes; lacunas fora da janela e adulteracao coordenada
de dados de origem nao sao comprovadas. Tratamento independente, resolucao
humana auditavel, chaves/ancoras e homologacao continuam pendentes.

### 21/12/2026 - Inventario historico de incidentes de custodia

Leitura SQL serializavel, somente consulta, derivada dos avisos e recibos
duraveis de AgentMessages sem corte temporal; sem nova tabela ou migration.
O inventario verifica identidade deterministica, par de destinatarios,
sequencias e recibos vinculados; falhas observadas continuam abertas para
revisao humana apos recuperacao e fora da janela da conciliacao de Ana.
Entrega ou recibo tecnicamente incompleto gera incidente enquanto pendente;
lacunas, conflitos e adulteracoes detectaveis sinalizam integridade incompleta.
Ausencia de registros sinaliza NO_EVIDENCE. Limite de 1024 avisos e 1024
recibos vinculados, com falha fechada se excedido. Incidentes historicos
sinalizam RISK_REVIEW_REQUIRED com IDs das evidencias validadas.
GET /api/ana/research/custody-incidents, politica RacRiskReviewer, no-store,
limite 1-100, contagem total e indicador de truncamento; indisponibilidade
ou recurso desativado retorna 503. ResearchCustody:IncidentsEnabled=false
por padrao e exige cadeia consultiva completa. TradingAuthorized=false.
152 testes direcionados aprovados, zero falhas, incluindo LocalDB exclusivo
temporario, persistencia apos recuperacao, adulteracao, lacuna e opt-in.
Sem criacao de tarefas, operacoes financeiras ou migracoes operacionais.
Inventario derivado, nao um registro independente de resolucao: nao comprova
integridade contra adulteracao coordenada da origem, recibos orfaos sem
aviso, ou exclusao conjunta de eventos finais. Resolucao humana auditavel,
homologacao operacional e aceite independente continuam pendentes.

### 21/12/2026 - Resolucao humana auditavel de incidentes

Opt-in separado ResearchCustody:ResolutionsEnabled=false, dependente de
toda a cadeia de custodia. POST /api/ana/research/custody-incidents/{correlationId}/resolution
usa a sessao RAC e politica RacHumanScientificReviewer, protecao CSRF
global, identificador do usuario autenticado e validacao no banco de usuario
ativo com papel Administrator/RiskReviewer, nao membro agente. Justificativa
obrigatoria e digest vinculado ao incidente e recuperacao posterior completos,
com avisos e recibos validos; somente a recuperacao mais recente elegivel
permite nova resolucao. A transacao serializavel revalida o digest e grava
registro de auditoria tipado em AgentMessages sem alteracao de schema.
Reenvio identico retorna a decisao anterior; conflito rejeitado. Inventario
separa abertas e resolvidas; adulteracao detectavel reabre em falha fechada.
Desativar o recurso restaura o inventario conservador sem fechamento.
TradingAuthorized=false e IndependentValidation=false. Nenhuma ordem,
tarefa de agentes ou migration operacional. A conciliacao de Ana continua
a exigir revisao humana e a verificar o monitor atual independentemente.
154 testes direcionados aprovados em worktree isolada, incluindo LocalDB
temporario e validacao de papel, recuperacao, digest, repeticao e adulteracao.
Nao ha prova criptografica independente contra reescrita coordenada do banco;
a decisao certifica revisao humana registrada, nao correcao fisica nem
validacao independente. Homologacao HTTP ponta a ponta, revisao independente
e operacional continuam pendentes.

### 21/12/2026 - Homologacao HTTP integrada e isolada

Servidor Kestrel em loopback com porta efemera, banco LocalDB exclusivo
temporario, middleware de seguranca e login nativos RAC, sem SSA ou
autenticacao simulada. Testes com recurso desativado e habilitado:
401 anonimo e sessao revogada, 403 perfil Viewer e CSRF ausente/duplicado,
400 limite/justificativa invalida, 503 desativado, 409 digest incorreto
ou decisao conflitante, 200 decisao vinculada ao revisor e reenvio identico.
Leitura no-store, contagem de abertas/resolvidas, indicador separado de
truncamento das resolucoes e reabertura conservadora apos adulteracao.
POST exige identidade unica da sessao nativa RAC e CSRF valido tambem
no manipulador. Confirmada ausencia de tarefas e ordens Testnet no
cenario integrado, e nenhum registro de auditoria no cenario desativado.
159 testes direcionados aprovados, zero falhas, incluindo os dois
cenarios HTTP e regressao dos endpoints consultivos de Ana.
Validacao de componentes e HTTP local, nao homologacao da aplicacao
operacional inteira nem garantia de integridade independente do banco.
Flags permanecem desabilitadas por padrao; aceite independente,
provisionamento de chaves/ancoras e homologacao operacional pendentes.

### 21/12/2026 - Verificacao criptografica de snapshot de custodia

Captura SQL serializavel, somente leitura, sem nova tabela. SHA-256 de
todos os campos das linhas de custodia (todos os fluxos) em ordem canonica
por ID, com conciliacao semantica do fluxo solicitado, contagens, deteccao
de rotas invalidas, correlacoes orfas e limites de 1024 por tipo.
Manifesto com identidade de fluxo e instante UTC, assinado externamente
com RSA-PSS SHA-256 (2048/3072/4096 bits), dominio versionado e verificacao
em tempo constante do pin da chave publica SPKI e hash do checkpoint
esperado. Ultimo checkpoint deve vir de fonte confiavel externa; assinatura
antiga mesmo valida nao substitui o hash esperado. Escopo, validade temporal
(maximo sete dias, leitura atual ate cinco minutos) e igualdade integral das
evidencias e contagens exigidos. Integridade incompleta nao valida.
A exclusao coordenada de transicao final e resolucao, mesmo mantendo
sequencia restante consistente, altera manifesto e e detectada.
161 testes direcionados aprovados, zero falhas, incluindo RSA efemera,
pin errado, checkpoint antigo, assinatura alterada, escopo/tempo, supressao
coordenada de registros em LocalDB exclusivo, e correlacao orfa.
Sem material de chave privada operacional, CLI, endpoint, worker ou
provisionamento. O mecanismo depende de captura confiavel, assinatura e
distribuicao independentes do ultimo hash; nao prova o estado anterior ao
primeiro checkpoint ou se fonte, chaves e ancoras forem comprometidas.
IndependentAcceptance=false, TradingAuthorized=false sempre. Aceite humano
independente, provisionamento externo e homologacao operacional pendentes.

### 21/12/2026 - Manifesto de confianca offline e gerenciamento de chaves publicas

Manifesto versionado por fluxo, emitido por autoridade RSA-PSS distinta
do assinante de snapshot, com SPKI canonico e SHA-256 fixado, vigencia UTC
de ate 30 dias, estado ACTIVE/REVOKED, checkpoint de evidencia e chave
publica vinculados. Exige pin da raiz, versao e hash exato do manifesto
mais recente obtidos de fonte independente; rejeita rollback, substituicao,
expiracao, revogacao e uso da mesma chave para as duas funcoes.
Rotacao ocorre por novo manifesto assinado externamente, nao por troca
automatica de chave; revogacao depende de distribuicao do novo pin externo.
CLI manual, sem acesso a banco ou rede: --custody-trust-payload manifest.json
e --custody-snapshot-payload snapshot.json retornam payload Base64 e SHA-256
para assinatura externa. --verify-custody-trust manifest.json root.der
root-signature.bin signed.json current.json snapshot-signature.bin stream-guid
trusted-version trusted-root-sha256 trusted-manifest-sha256 maximum-age-minutes
verifica manifesto e snapshot, retorna 0 apenas se todos os checks passarem,
2 para uso invalido e 3 para rejeicao. Entradas JSON canonicas sem BOM,
duplicatas ou campos desconhecidos; limites de tamanho e leitura somente.
164 testes direcionados aprovados, zero falhas, incluindo rotacao,
revogacao, rollback, substituicao de raiz, separacao de chaves, CLI,
arquivos temporarios e dispatch do executavel. Chaves RSA efemeras somente
nos testes. Nenhuma chave privada lida ou gravada pela CLI.
Nao constitui provisionamento operacional, assinatura por autoridade real,
captura confiavel via CLI, distribuicao segura ou aceite independente;
esses procedimentos exigem ambiente externo e autorizacao separada.
IndependentAcceptance=false, TradingAuthorized=false; sem operacoes
financeiras, migrations ou deploy. Homologacao operacional pendente.

### 21/12/2026 - Exportacao canonica autorizada de snapshot

GET /api/ana/research/custody-snapshot, autenticao nativa RAC com politica
RacHumanScientificReviewer, uma identidade de sessao e papel humano.
Usuario ativo e nao identificado como agente revalidado no banco na mesma
transacao serializavel de leitura que captura o manifesto. Escopo pelo
AlertStreamId configurado, nao fornecido pelo cliente. Opt-in separado
ResearchCustody:SnapshotExportEnabled=false e exige cadeia de resolucoes.
HTTP 401/403 para acesso indevido, 503 quando desabilitado/indisponivel,
409 se evidencia ausente/incompleta, 200 com anexo JSON canonico sem BOM
somente para inventario MATCHED. Sem cache, sem ranges e nosniff.
Exporta apenas digest das linhas, escopo, timestamp UTC, integridade e
contagens; sem conteudo dos registros, justificativas, identidades dos
revisores ou chaves. X-RAC-Checkpoint-SHA256 e fingerprint informativo,
nao ancora confiavel; pin deve vir da autoridade externa. Nenhuma assinatura,
upload, ordem, tarefa ou alteracao do banco por GET. O arquivo gerado
e aceito diretamente por --custody-snapshot-payload.
167 testes direcionados aprovados, zero falhas, incluindo 3 novos cenarios
de opt-in, autorizacao, exportacao canonica, revogacao de sessao, adulteracao,
CLI e leitura isolada LocalDB. Recurso nao habilitado em producao.
A exportacao nao comprova autoridade independente, transporte externo,
distribuicao de chaves ou validacao operacional. Provisionamento efetivo,
aceite independente e homologacao operacional permanecem pendentes.

### 21/12/2026 - Ensaio ponta a ponta de custodia API e CLI externa

Teste ResearchAbstentionCustodyEndToEndTests: Kestrel local em porta
efemera, LocalDB exclusivo, login nativo RAC, aviso de falha e recuperacao,
recibos Ana/Carlos, POST de resolucao humana com CSRF e digest atual.
Exportacao autenticada dos arquivos signed.json e current.json.
Executavel RAC.HistoryResearch em processos separados, com comandos
--custody-snapshot-payload, --custody-trust-payload e --verify-custody-trust.
Payloads gerados pela CLI e assinados em memoria no harness de teste com
duas chaves RSA efemeras distintas, fora da DI da API e do processo CLI.
Somente seis arquivos publicos temporarios (manifesto, chave publica raiz,
duas assinaturas e dois snapshots); sem arquivos de chave privada.
Pin da raiz e hash/versao do manifesto entregues ao verificador pelo
harness, em vez de confiar nos headers HTTP. Captura atual com mesmo digest
retorna exit 0: manifesto, assinatura e snapshot verificados, sem aceite
independente ou autorizacao financeira. Exclusao coordenada de ultima
transicao e resolucao no LocalDB de teste deixa cadeia restante MATCHED;
novo snapshot exportado difere da ancora e a CLI retorna exit 3 com
CUSTODY_SNAPSHOT_CHANGED. Nenhuma tarefa ou ordem Testnet criada.
168 testes direcionados aprovados, zero falhas; banco e arquivos de teste
removidos. Ensaio integrado isolado, nao aceite humano por autoridade
independente real. Flags operacionais mantidas desativadas.

Proxima homologacao depende de autoridade e custodiante externos nomeados,
ambiente segregado para chaves privadas, distribuicao segura de pins/versao,
politica de validade/rotacao/revogacao e teste de falha fisica. Nao criar
chaves de producao, habilitar endpoint ou assinar evidencias operacionais
sem autorizacao e responsabilidades definidas. A evidencia independente
deve registrar autoridade, escopo, checkpoint, instante, resultado e
decisionamento humano; assinatura tecnica nao equivale a esse aceite.

### 21/12/2026 - Recuperacao sem marcador de intencao

Commit e78d30c: reconcilia journal e checkpoint sob lock mesmo sem
marcador pendente. Divergencia bloqueia recuperacao manualmente; teste
de regressao preserva checkpoint. 22 testes direcionados aprovados,
zero falhas, em worktree isolada. Homologacao externa permanece pendente.

### Validacao integrada - 21/12/2026

- Referencia: 8a6f356bbe2d47711a7fb8b30c367cb7084b19d5.
- Filtro derivado dos 24 arquivos de testes mapeados no requisito 23.24.
- Resultado: 160/160 aprovados, zero falhas e zero ignorados; TEST_EXIT=0.
- Oito projetos compilados em worktree isolada; duracao total 47,29 s.
- Evidencia tecnica automatizada, sem aceite independente ou homologacao definitiva.
