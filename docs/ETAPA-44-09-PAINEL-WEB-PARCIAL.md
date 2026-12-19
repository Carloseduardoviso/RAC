# Etapa 44.09 — Painel Web documental de melhorias (parcial)

Data: 2026-12-17. Implementacao local, nao publicada.

## Componentes

- `src/RAC.Web/wwwroot/improvements.html`: painel com indicadores, busca e filtro por estado, tabela de propostas e secoes de observacoes e experimentos.
- `src/RAC.Web/wwwroot/improvements.js`: consulta apenas GET de API com cookie de sessao, verifica invariantes de modo somente leitura e renderiza textos com `textContent` (sem HTML de origem executavel).
- `src/RAC.Api/RacImprovementDashboard.cs`: rota GET `/api/improvements/dashboard` autorizada exclusivamente a administradores ou revisores de risco via `RacRiskReviewer`; interpreta o registro e relatorios de triagem, avaliacao e priorizacao, bem como experimentos e observacoes documentais. Falhas ou divergencias retornam HTTP 503 e nao dados parciais. A resposta nunca afirma aprovacao, homologacao, verificacao independente ou operacoes financeiras autorizadas.
- `src/RAC.Web/Program.cs`: proxy acrescenta apenas esta rota GET a lista permitida; nao existe POST/PATCH/DELETE de melhorias.
- `src/RAC.Web/wwwroot/index.html`: atalho `Melhorias` no painel de sessao.
- `tests/RAC.Tests/RacImprovementDashboardTests.cs`: testes para estado consultivo, dados invalidos, report inconsistente, duplicidade e ausencia de arquivo.

## Limitacoes e proxima entrega

A origem e o diretorio `docs/` do repositorio local; os relatorios devem existir e estar reconciliados, sem atualizacao automatica neste painel. O historico exibe observacoes e protocolos declarados; **nao** e uma trilha de alteracoes de status ou aprovacoes humanas auditadas. A tela Web e estatica e pode ser aberta sem autenticacao, mas a API protegida nao retorna os registros sem sessao autorizada. Ainda faltam implantacao, teste autenticado ponta a ponta, testes negativos reais HTTP 401/403, persistencia de transicoes com trilha imutavel e workflow formal de aprovacao/rejeicao, todos sob revisao humana.

Nenhuma transacao REAL/TESTNET, instalacao, implantacao, migracao de banco, commit, push ou mudanca de permissoes foi executada.

## Atualizacao de desenvolvimento - 2026-12-17

- 44.09.01: testes HTTP de painel com cookies sinteticos (401 anonimo, 403 operador, 503 para revisores autorizados com documentos indisponiveis, no-store); validacao de sessao real e retorno 200 ponta a ponta pendentes.
- 44.09.02: RacImprovementDecision valida parecer humano APROVAR/REJEITAR, identidade, justificativa de 20 a 2000 caracteres e estado TRIAGEM; nenhum direito financeiro.
- 44.09.03: RacImprovementDecisionStore persiste parecer interno em rac.ImprovementDecisions (migration 20261217170649_ImprovementDecisionAudit), com ID, SHA-256 da proposta apresentada pelo painel, revisor, papel, justificativa e data UTC; verifica usuario ativo e papel no SQL, exclui identidade de agente, recusa versao divergente e parecer duplicado por revisor/versao. A migration inclui indice unico, restricoes e trigger de UPDATE/DELETE; EF tambem recusa alteracoes e exclusoes rastreadas.
- Testes direcionados RacImprovement: 15 aprovados, zero falhas, zero ignorados (22,91 s total; 6 s de testes). Integracao LocalDB em banco temporario isolado: migration, registro de parecer, recusa de digest divergente e duplicidade, bloqueio SQL direto de UPDATE e DELETE (erro 51006), preservacao de estado TRIAGEM e limpeza do banco testado.
- Limites: parecer nao altera status, nao aprova implementacao nem concede acesso financeiro. Digest abrange a proposta exibida pelo painel, nao atesta todo o arquivo de origem. Trigger nao protege contra administradores que possam desabilita-lo, TRUNCATE ou DDL; restricoes de privilegios e backup/auditoria independente ainda necessarios. Sem endpoint de escrita, interface, workflow de transicoes, ou migration aplicada em banco operacional.


## Atualizacao 44.09.04 - API de parecer humano - 2026-12-17

- Rotas protegidas por sessao RAC: GET /api/improvements/{proposalId}/review, GET /api/improvements/{proposalId}/decisions e POST /api/improvements/{proposalId}/decisions. Apenas Administrator ou RiskReviewer ativo no banco, sem identidade de agente. POST exige CSRF, JSON restrito, limite de 16384 bytes, digest SHA-256 e justificativa; historico limitado a 100 registros com indicador de truncamento.
- Teste HTTP usando Kestrel local, cookie emitido pelo login RAC real e banco SQL LocalDB descartavel: anonimato 401, operador 403, usuario desabilitado 401, CSRF ausente 403, digest divergente e duplicado 409, campo extra e decisao invalida 400, leitura 200, parecer 200, historico auditado e status TRIAGEM inalterado. Invariantes de nao autorizacao financeira e de transicao verificados.
- Regressao direcionada RacImprovement: 15 testes aprovados, 0 falhas, 0 ignorados. Nenhuma migration aplicada em banco operacional; sem alteracao de flags financeiras.
- Pendente: proxy Web restrito, interface de parecer, testes de navegador/proxy, homologacao independente, workflow de transicoes e implantacao. Painel documental continua somente leitura; a API de parecer nao concede aprovacao de implementacao.

## Atualizacao 44.09.05 - interface de parecer e proxy Web - 2026-12-17

- Proxy Web `src/RAC.Web/Program.cs`: somente GET `/api/improvements/MEL-NNNNNN/review`, GET `/api/improvements/MEL-NNNNNN/decisions` e POST `/api/improvements/MEL-NNNNNN/decisions` para identificadores com seis digitos e sem query string. Outros metodos, caminhos e variantes recusados. Cookie `RAC.Session` encaminhado apenas por requisicao, nunca partilhado entre usuarios. POST exige `X-RAC-CSRF: 1`, JSON e limite de 16 KiB.
- `improvements.html` e `improvements.js`: botao de consulta por proposta; nova secao de parecer humano e historico auditavel, separada do historico documental. `improvements-review.js`: leitura autorizada, digest SHA-256 corrente, escolha APROVAR/REJEITAR, justificativa de 20-2000 caracteres, confirmacao explicita, envio com CSRF, tratamento 401/403/404/409/503, anti-duplo envio, validacao fail-closed dos indicadores financeiros e renderizacao segura por `textContent`.
- Teste `tests/frontend/improvements-proxy.test.js`: servidor ASP.NET RAC.Web real com backend HTTP isolado; exercita somente rotas permitidas, 401, 403, 404, 409, 503, CSRF 403, tipo 415, payload 413, encaminhamento de cookie e corpo sem autorizacoes financeiras.
- Teste `tests/frontend/improvements-browser.test.js`: Edge isolado via DevTools e backend de teste, verifica selecao de proposta, justificativa curta recusada, parecer unico registrado, historico exibido, XSS tratado como texto, controle de permissoes e nenhuma ativacao. Execucao opt-in com `RAC_TEST_BROWSER`.
- Nenhuma acao da tela altera estado da proposta, aprova implementacao, executa negociacoes REAL/TESTNET, habilita agentes ou cria permissoes financeiras. API continua impondo papel humano ativo do banco; interface nao substitui autorizacao backend.
- Entrega parcial: proxy e interface implementados localmente; permanecem pendentes migracao operacional sob janela autorizada, homologacao independente, workflow auditavel de transicoes de estado, revisao de privilegios SQL e implantacao. Nenhuma operacao financeira.

## Incremento 44.09.06 - pre-avaliacao de transicoes de estado - 2026-12-18

- `RacImprovementTransitionPolicy` documenta as arestas candidatas do fluxo PROPOSTA, TRIAGEM, APROVADA, PLANEJADA, EM_EXECUCAO, HOMOLOGADA, REJEITADA, ADIADA e APOSENTADA; estados terminais nao oferecem transicao candidata. A politica e exclusivamente consultiva e retorna sempre `statusTransitionAuthorized=false` e `financialAuthorization=false`.
- Regras consultivas: vinculo da proposta ao digest SHA-256 da versao documental atual, pareceres APROVAR por administrador e revisor de risco com identidades distintas, recusa de digest antigo, registro de rejeicoes, pendencias documentais, limite de auditoria de 10000 opinioes e bloqueio de registros inconsistentes.
- Gates permanentes nao satisfeitos: autorizacao formal do proprietario, verificacao independente das evidencias e mecanismo auditavel/atomico de persistencia de transicoes. Ate concluir todos os gates, NENHUMA transicao pode ser autorizada; pareceres humanos isolados nunca concedem esse direito.
- Novo GET protegido `/api/improvements/{proposalId}/transition-readiness` usa a sessao RAC e revalida papel humano ativo diretamente no banco; proxy aceita somente GET exato de `MEL-NNNNNN` sem query. Nao existem POST/PATCH/DELETE de transicoes.
- Painel de pareceres exibe estados candidatos, contagem de revisores independentes e bloqueios em linguagem clara, somente leitura, com renderizacao `textContent` e contrato de resposta que recusa flags de autorizacao indevidas.
- Testes C# cobrem as nove situacoes documentais, falta de pareceres, digest divergente, rejeicao, mesma identidade representando dois papeis e invariantes financeiros. Integracao LocalDB com sessao RAC real verifica 401/403, respostas 200, ausencia de POST e preservacao do estado. Testes frontend validam Edge, proxy e estados de bloqueio. Nao aplicar migration nem implantar em producao nesta etapa.
- Proxima etapa: projetar comprovacao de autorizacao do proprietario e atestado de evidencia independente, ledger append-only para eventos de transicao com atomicidade e concorrencia, revisao de privilegios SQL e homologacao formal antes de qualquer mudanca de estado.

## Incremento 44.09.07 - solicitacoes de transicao auditadas, pendentes - 2026-12-18

- Entidade e migration `ImprovementTransitionRequestAudit` para a tabela SQL `rac.ImprovementTransitionRequests`, exclusivamente para solicitacoes, nunca transicoes executadas. Campos: ID, proposta, digest da versao documental, estado de origem, estado candidato pretendido, solicitante humano, papel, justificativa e timestamp UTC.
- EF Core impede UPDATE/DELETE; migration adiciona trigger SQL `TR_ImprovementTransitionRequests_AppendOnly` que rejeita UPDATE/DELETE (51007), restricoes de papel, estados e justificativa, indice unico por proposta/versao/destino/solicitante e indice de consulta.
- `RacImprovementDecisionStore`: revalida usuario humano ativo, digest atual e aresta candidata da maquina de estados; rejeita repeticoes e justificativas fora de 20-2000 caracteres. Transacao serializavel e identidade/timestamp exclusivamente do servidor. Historico limitado a 100 com indicador de truncamento.
- API com sessao RAC: GET e POST `/api/improvements/{proposalId}/transition-requests`. POST usa CSRF, JSON estrito, limite 16384 bytes; rejeita propriedades de autorizacao financeira e destinos fora da maquina. Proxy Web restrito a `MEL-NNNNNN`, sem query e sem rota de execucao/aplicacao de transicoes.
- Painel Web integrado: formulario para registrar solicitacao de analise, justificativa obrigatoria, confirmacao explicita e historico somente textual, com `textContent`, sem transicao efetiva. Respostas seguem `statusTransitionAuthorized=false` e `financialAuthorization=false`.
- Testes direcionados .NET usam SQL LocalDB descartavel e sessao RAC real para HTTP 401/403, CSRF 403, digest desatualizado 409, caminho invalido 400, propriedade extra 400, resposta pendente 200, duplicidade 409, append-only SQL e estado de proposta inalterado. Testes Edge e proxy validam formulario e bloqueios com backend sintetico.
- Limites: registro de solicitacao nao equivale a aprovacao do proprietario, homologacao ou concessao de privilegio financeiro. Ainda faltam comprovacao de autorizacao do proprietario, atestado independente das evidencias, mecanismo atomico de aplicacao de transicoes, revisao dos privilegios SQL, migration em ambiente operacional autorizada, homologacao e deploy. Nenhum dado operacional ou ordem REAL/TESTNET alterado.

## Regressao HTTP adicional 44.09.07 - 2026-12-18

- Ampliada `tests/RAC.Tests/RacImprovementSqlAuditTests.cs` para exercitar o POST de solicitacoes com sessao RAC real e SQL LocalDB descartavel: anonimato 401; ID de proposta e query invalidos 400; tipo de conteudo nao JSON 415; corpo acima de 16 KiB 413; justificativa curta e destino proibido 400; nenhuma solicitacao indevida e nenhuma alteracao do estado documental.
- Resultado local direcionado: `dotnet test tests/RAC.Tests/RAC.Tests.csproj --no-restore --filter 'FullyQualifiedName~RacImprovementSqlAuditTests|FullyQualifiedName~RacImprovementTransitionRequestAuditTests' --verbosity quiet`: 5 aprovados, 0 falhas, 0 ignorados. `node --test tests/frontend/improvements-proxy.test.js`: 1 aprovado, zero falhas. Nao constituem regressao integral nem homologacao operacional.
- Testes adicionais reforcam a negativa de autorizacao implicita: solicitacoes continuam apenas pendentes, statusTransitionAuthorized=false e financialAuthorization=false. Migration em producao, aplicacao de transicoes, autorizacao financeira e deploy nao executados nesta regressao.



## Incremento 44.09.08 - declarações documentais não verificadas - 2026-12-18

- Nova entidade `RacImprovementTransitionAttestationRecord` vinculada por FK à solicitação de transição pendente: proposta e digest documental, tipo `OWNER_EVIDENCE` (admin) ou `INDEPENDENT_EVIDENCE` (revisor de risco), identificador do ator, referência documental, SHA-256 informado, justificativa e registro UTC.
- O status é SEMPRE `DECLARED_UNVERIFIED`. Trata-se de documentação declarada: nem a identidade do proprietário, nem o arquivo de origem, nem a sua autenticidade foram verificados. O SHA-256 é apresentado como valor informado por usuário, NÃO calculado ou validado contra arquivo custodiado nesta etapa. Registrar declarações NÃO concede autorização de proprietário, atestado de revisão independente, transição de estado ou permissão financeira.
- Migration gerada `ImprovementTransitionEvidenceDeclarations` com tabela `rac.ImprovementTransitionAttestations`, FK restritiva a solicitação, índice exclusivo por solicitação/tipo/ator, checks de tipo/papel/status/justificativa e trigger SQL append-only `TR_ImprovementTransitionAttestations_AppendOnly` (THROW 51008 para UPDATE/DELETE), além de guarda em EF Core; migration NÃO aplicada a ambiente operacional.
- API com sessão RAC e política de revisor humano: GET e POST `/api/improvements/{proposalId}/transition-attestations`. POST exige CSRF, JSON sem propriedades extras, 16 KiB máximo, solicitação existente e atualizada, digest/estado documental correspondente e aresta candidata. Somente administrador pode declarar documento do proprietário; somente RiskReviewer pode declarar revisão independente, e esse usuário deve ser diferente do solicitante e de quem declarou documento de proprietário. A verificação de perfil é refeita no banco.
- Respostas GET e POST possuem `ownerAuthorizationVerified=false`, `independentEvidenceVerified=false`, `statusTransitionAuthorized=false` e `financialAuthorization=false`. Histórico no máximo 100 registros e indicador de truncamento; interface usa `textContent` e recusa flags de autorização indevidas.
- Painel Web adiciona formulário de referência, SHA-256, justificativa, tipo, pedido pendente e confirmação explícita da natureza não verificada. O histórico sempre identifica declarações como NÃO VERIFICADAS, sem ação para mudança de estado ou habilitação de ordens.
- Testes .NET: modelo e migration (append-only/índice/checagem), SQL LocalDB isolado de ponta a ponta, CSRF, identidades não autorizadas, separação de papéis, prevenção de autorrevisão, rejeição de campos extras, duplicidade, preservação de `TRIAGEM` e trigger de UPDATE/DELETE. Testes de navegador Edge e proxy Web exercitam consulta, renderização segura e recusas. Nenhuma negociação PAPER/TESTNET/REAL ou deploy operacional executado.
- Ainda faltam cadastro e verificação formal do proprietário, custódia/validação real do arquivo-fonte e hash, protocolo de revisão independente verificada, trilha atômica de transição, privilégios SQL revisados, migração em janela aprovada e homologação humana independente.

## Incremento 44.09.09 - conferencia de hash de arquivos com independência funcional - 2026-12-18

- API RAC adiciona `GET/POST /api/improvements/{proposalId}/evidence-integrity`. POST recebe o ID da declaracao e os bytes de um arquivo como base64, com limite real de 1 MiB de dados e corpo JSON limitado a 1.500.000 bytes. Requer sessao RAC, perfil humano ativo, CSRF, JSON estrito, caminho exato sem query; nenhuma rota de execucao ou troca de status foi criada.
- O servidor calcula SHA-256 dos bytes RECEBIDOS e compara com `EvidenceSha256` declarado na etapa 44.09.08. Divergencia retorna HTTP 422 e NAO grava recibo. Formatos invalidos e arquivos vazios/grandes sao rejeitados. Os bytes nao sao persistidos na tabela de auditoria nem salvos como documentos em disco pela aplicacao; integracao de custodia, assinatura e origem real do arquivo continua ausente.
- A conferencia funcional deve ocorrer por perfil diferente do autor da declaracao e do solicitante da transicao. Documento `OWNER_EVIDENCE` exige checker `RiskReviewer` independente; `INDEPENDENT_EVIDENCE` exige checker `Administrator` independente. Identidade e papel sao revalidados contra o banco local RAC; nao usa SSA. O checker nao certifica titularidade real, assinatura ou validade juridica.
- Nova entidade `RacImprovementEvidenceIntegrityRecord` e migration local `20261218142630_ImprovementEvidenceIntegrityChecks`: recibos append-only `HASH_MATCH_ONLY`, digest declarado e calculado, bytes contados, actor, papel, declaracao vinculada, solicitacao, proposta, digest e data UTC. Restricoes SQL, indice unico por declaracao, FK restritiva e trigger `TR_ImprovementEvidenceIntegrity_AppendOnly` (erro 51009 em UPDATE/DELETE). Sem aplicacao da migration em ambiente operacional.
- API retorna invariavelmente `ownerAuthorizationVerified=false`, `independentEvidenceVerified=false`, `statusTransitionAuthorized=false` e `financialAuthorization=false`, inclusive apos sucesso na comparacao. GET apresenta historico limitado a 100 recibos e indicador de truncamento. O estado documental nao e alterado.
- Interface do painel solicita um arquivo ate 1 MiB e a declaracao correspondente; aviso de privacidade, confirmacao explicita, validacao local, historico textual com `textContent` e resultado `HASH_MATCH_ONLY`. Nao executa arquivos nem cria ordens.
- Testes .NET com SQL LocalDB descartavel verificam hash certo/errado, HTTP 422, CSRF 403, propriedades extras 400, autenticao por cookie RAC, rejeicao de auto-revisao/solicitante, duplicidade 409, imutabilidade SQL 51009 e ausencia de mudanca em TRIAGEM. Testes de navegador Edge e proxy revisam formulario, limites e bloqueios. Regressao total: 44 testes .NET e 33 frontend aprovados, 0 falhas.
- Proxima dependencia: cadastro verificavel de proprietario, prova formal de identidade/assinatura, custodia segura e assinatura do arquivo original, homologacao da revisao independente, privilegios SQL de producao, mecanismo atomico de transicao e autorizacao humana especifica. `HASH_MATCH_ONLY` NUNCA constitui autorizacao para transicao, codigo ou negociacao financeira.

## Incremento 44.09.10 - preflight consultivo de evidencias - 2026-12-19

- `RacImprovementEvidencePreflight` introduz verificacao deterministica fail-closed de consistencia entre solicitacao, versao documental, declaracoes e recibos de hash. Identifica ausencias, duplicidades, vinculos orfaos, separacao de identidade e papel, divergencia de status, hash, tamanho e limites de registros.
- `RacImprovementDecisionStore.ReadEvidencePreflightAsync` consulta somente leitura sob transacao serializavel e revalida sessao RAC de revisor humano ativo, sem SSA; GET `/api/improvements/{proposalId}/evidence-preflight?transitionRequestId=<GUID>` exige exatamente um parametro e identificador de proposta valido. Nao existe endpoint de efetivacao de transicao.
- Mesmo quando hashes conferem, o parecer permanece `BLOCKED_ADVISORY_ONLY`: identidade real do proprietario, assinatura, custodia e homologacao de revisao independente continuam nao verificadas. Indicadores de autorizacao de proprietario, revisao, estado e financas permanecem `false`.
- `RacImprovementEvidencePreflightTests` adiciona tres testes de bloqueio: falta de evidencia, solicitacao desatualizada/recibo orfao e hash correspondente sem aprovacao. Build RAC.Api sem erros ou avisos; regressao direcionada RacImprovement: 47 aprovados, zero falhas, zero ignorados; `git diff --check` sem problemas.
- Escopo local e parcial: API de preflight ainda requer teste HTTP autenticado e proxy/painel, revisao de consistencia em dados reais, homologacao humana e CI remoto. Nao houve migration operacional, deploy, alteracao de estados ou operacao financeira.

## Complemento 44.09.10 - proxy, painel e homologacao isolada - 2026-12-19

- Proxy GET estrito para `evidence-preflight` com GUID D nao vazio, parametro unico e sem aceitar POST ou DELETE; painel consulta pedido vigente e valida todas as flags false antes de exibir bloqueios como texto.
- Teste HTTP autenticado LocalDB verifica resposta de bloqueio, no-store, parametro extra e pedido inexistente; teste proxy real verifica 401/403, forwarding exato e rejeicao de metodo/parametros extras. Edge isolado confirma consulta e renderizacao literal de texto potencialmente executavel. Ajuste do teste proxy: conexoes independentes apos 413 para evitar reutilizacao de socket encerrado; nenhuma flexibilizacao do limite.
- Evidencia local: 47 testes .NET, 1 proxy e 1 navegador, zero falhas. 44.09.10 concluida tecnicamente no escopo consultivo isolado; 44.09 permanece parcial. CI remoto, verificacao de identidade/custodia, revisao humana e implantacao continuam pendentes, sem operacoes financeiras.

## Incremento 44.09.11 - protocolo de assinatura isolado - 2026-12-19

- `RacImprovementOwnerSignature` prepara protocolo versionado ECDSA P-256/SHA-256 com bytes canonicos vinculando solicitacao, identificador/digest da proposta, destino, digest da evidencia, signatario e expiracao UTC; verifica assinatura P1363 contra chave publica SPKI previamente fixada e identidade esperada. Prazo maximo 24 horas na verificacao.
- Ensaio exclusivamente sintetico: chave temporaria, alteracao de campos, chave incorreta, expiracao e formatos invalidos; 48 testes RacImprovement aprovados, zero falhas/ignorados. Mesmo assinatura valida retorna ownerAuthorizationVerified=false, statusTransitionAuthorized=false e financialAuthorization=false. Nao cria chave real, cadastro, endpoint ou persistencia, nao prova identidade real nem impede replay por si so.
- Etapa parcial: antes de integrar, o proprietario deve definir cadastro verificavel e procedimento aprovado de custodia da chave publica, revogacao, anti-replay e revisao humana independente. Nao confundir administrador local com proprietario formal. Nenhuma autorizacao, mudanca de estado, migration operacional ou implantacao.

## Incremento 44.09.12 - protecao de privilegios SQL em laboratorio - 2026-12-19

- `deploy/sql/runtime-role.sql` exige presenca das oito tabelas auditaveis antes de modificar permissoes e acrescenta DENY UPDATE/DELETE nas quatro tabelas de melhorias, preservando SELECT/INSERT. Nao configura login, nao cria identidade operacional nem aplica migrations.
- `RacImprovementRuntimeRoleTests` aplica o script duas vezes em SQL LocalDB descartavel, cria usuario de laboratorio sem login, e confirma via HAS_PERMS_BY_NAME leitura/insercao permitidas e UPDATE/DELETE/ALTER negados. 1 teste direcionado aprovado em DESKTOP-MI73RHO, zero falhas. A identidade SQL de producao e a aplicacao operacional seguem pendentes. Nenhuma autorizacao financeira.
- Dependencia de 44.09.11: cadastro e prova formal do proprietario continuam pendentes; nao impedem desenvolvimento independente de protecoes e testes. Guardar bloqueios sem marcar 44.09 como integralmente concluida.


## Incremento 44.09.13 - anti-replay em laboratorio - 2026-12-19

- `RacImprovementOwnerReplayLab` valida assinatura sintetica antes de consumir ID de solicitacao em registro local e limitado; bloqueio sincronizado admite uma unica gravacao concorrente. Variantes assinadas com mesmo ID permanecem duplicadas mesmo apos expiracao original; a capacidade esgotada recusa novos registros sem eviction.
- Regressao direcionada RacImprovement: 52 aprovados, 0 falhas, 0 ignorados (inclui 3 novos testes de invalidade/expiracao, variante e capacidade, concorrencia com 32 tentativas).
- Prototipo de laboratorio, sem API, persistencia, autorizacao ou integracao de transicao. A protecao desaparece no reinicio e nao abrange processos distintos. Pendente registro duravel atomico, identidade formal, revogacao, custodia e revisao independente. Nenhuma operacao financeira, deploy ou migration operacional.


## Incremento 44.09.14 - vigencia e revogacao em laboratorio - 2026-12-19

- `RacImprovementOwnerKeyPolicyLab` verifica janela de vigencia, identidade esperada, SHA-256 da chave SPKI fixada, expiracao do pedido dentro da vigencia da chave e ausencia de revogacao. Qualquer revogacao informada, inclusive incoerente no futuro, bloqueia; depois aplica verificacao criptografica P-256.
- Regressao RacImprovement: 53 aprovados, 0 falhas, 0 ignorados, incluindo teste de chave incorreta, revogacao, janela invalida, expiracao e flags de autorizacao sempre falsas. Snapshot sintetico fornecido pelo chamador, nao cadastro real nem lista de revogacao confiavel. Nao integrado ao mecanismo anti-replay nem a API; persistencia atomica e titularidade formal continuam pendentes.
- Avancar no trabalho independente 44.10 (revisao periodica consultiva), sem marcar 44.09 concluida nem habilitar operacoes financeiras.
