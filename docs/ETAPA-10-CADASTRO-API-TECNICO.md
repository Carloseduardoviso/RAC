# Etapa 10.02/10.03 - API administrativa de metadados

Incremento de codigo sobre f542492. A API utiliza BrokerAccountMetadataStore, BrokerAccountDirectoryPolicy e o adapter publico Binance ja configurado. Nao cria novo cliente HTTP, nao consulta o adapter, nao acessa cofre, credenciais, saldos, ordens, risco ou corretoras externas. A alteracao em Program.cs consiste apenas em AddBrokerAccountMetadata e MapBrokerAccountMetadataEndpoints.

## Contrato

Todas as rotas abaixo exigem RacWalletOwner (RacSession autenticada, papel Administrator), e respostas de metadata retornam Cache-Control: no-store. OwnerId e derivado exclusivamente de uma identidade autenticada RAC com claims de usuario e papel; a autenticacao existente valida usuario ativo, role e sessao persistida. Nao existe OwnerId no contrato JSON; campos desconhecidos sao rejeitados. Query/header enviados pelo cliente nao selecionam proprietario. O middleware existente continua exigindo exatamente X-RAC-CSRF: 1 nas mutacoes.

- GET /api/admin/broker-accounts: lista somente metadata pertencente ao proprietario autenticado.
- GET /api/admin/broker-accounts/providers: catalogo limitado ao adapter registrado Binance PAPER, capacidades declaradas e registradas, sem prometer homologacao.
- GET /api/admin/broker-accounts/{accountId}/{provider}/{environment}: lookup exato dentro do proprietario; ausente/escopo cruzado responde 404 sem expor a outra conta.
- POST /api/admin/broker-accounts: JSON provider, environment, displayName, referenceCurrency. Cria GUID no servidor, sempre Disabled; Binance PAPER unico cadastro oferecido neste incremento.
- PUT /api/admin/broker-accounts/{accountId}/{provider}/{environment}: JSON displayName, referenceCurrency, state, version. Escopo imutavel; rowversion Base64 canonico (CAS); versao vencida retorna 409, metadata invalida retorna 400, alvo ausente/cruzado retorna 404. Estados aceites DISABLED e PAPER_PUBLIC_READ_ENABLED; habilitacao requer ambiente PAPER e adapter registrado. Metadados legados Testnet/Real desabilitados podem ser lidos/desabilitados, jamais habilitados pela API atual.

Resposta de metadata contem accountId, provider, environment, displayName, referenceCurrency, state, version, createdUtc, updatedUtc e tradingAuthorized=false. Nenhum segredo ou identificador de outro proprietario e retornado. Falha SQL recebe erro generico 503; conflito sem exposicao de detalhes de banco. O estado PAPER_PUBLIC_READ_ENABLED configura somente admissibilidade de leitura publica; a API nao possui rota que despache consulta, ordem ou transacao. Nao existe cadastro real na corretora.

Esta entrega valida a API e persistencia de metadata local. A tela Web, integracao/administracao de credenciais, teste de conexao por provedor, catalogo homologado ampliado, revisao das permissoes do runtime SQL e homologacao integrada seguem pendentes. Nenhuma autorizacao TESTNET/REAL, sem operacoes, migrations operacionais, alteracao de auth/roles, deploy ou push.

## Evidencia

RED inicial: testes antes da implementacao falharam por inexistencia de AddBrokerAccountMetadata e MapBrokerAccountMetadataEndpoints (CS1061). GREEN HTTP: teste real loopback Kestrel com RacAuthentication existente, usuarios/sessoes persistidos em banco LocalDB descartavel RAC_BROKER_METADATA_HTTP_<GUID>, adapter HTTP falso que falha se chamado. Regressoes finais Release -m:2: 34 aprovados, zero falhas, zero skips, DOTNET_EXIT=0; build dependentes sem warnings. Inclui teste HTTP novo, teste SQL integrado, 31 regressoes Stage10 e teste de politica HTTP organizacional existente.

Comprovado: 401 anonimo, 403 Operator/RiskReviewer, CSRF ausente/repetido rejeitado; JSON com ownerId ou apiKey inesperados rejeitado; catalogo apenas Binance PAPER; cadastro Disabled; lookup/edicao cruzados 404; query/header spoof owner ignorados; Testnet legado nao habilitavel; REAL nao cadastrada; stale CAS 409; no-store em catalogo, leitura/lista, criacao, edicao e conflito; DELETE/PATCH/POST item bloqueados; historico SQL somente das mudancas validas, nenhuma ordem Testnet e nenhuma chamada do adapter (zero). Testes usam senhas/usuarios sinteticos, nunca segredos reais. Banco removido no finally.

Program.cs: diff exatamente duas insercoes, sem alteracoes de auth/DbContext/migrations. Suite ampla integrada precisa de evidencia separada.
