# Etapa 11.01/11.19 - limite de sessao na publicacao do catalogo historico

## Lacuna confirmada e limite da correcao

O GET administrativo /api/admin/instrument-catalog/history autenticava a identidade antes de ler o arquivo SQL, mas publicava o Summary apos o await sem revalidar a sessao. No teste HTTP/SQL real com cookie de fixture, a sessao foi revogada entre autenticacao/autorizacao e handler: o RED retornou 200 (Summary JSON); nao houve acesso a conta ou dados reais. Gravidade P2: autorizacao de metadados globais, nao exposicao de saldo, ordem ou credencial.

O handler usa a prova exata de proprietario ja existente (RacAnaChecklistSessionVerifier.ExactOwner) e verifica novamente o mesmo usuario, sessao, nome, role, versao de senha, enabled e expiracao antes de publicar o resultado. A transacao serializavel curta do verificador existente e somente leitura, nao engloba a consulta do catalogo, nao modifica grants, DI, schema ou mecanismo de autenticacao global; expiracao revalidada apos commit. Orcamento de 5 s para verificacao; sessao indisponivel/timeout genera 503 sem payload, invalida 401 sem resumo e no-store. Ausencia/corrupcao de schema, limites e replay historico mantem as protecoes existentes. Nao pretende eliminar toda corrida posterior ao ultimo ponto de verificacao, autenticar origem do catalogo ou autorizar negociacao.

## Evidencia de regressao isolada

- Base f725965. RED 336: restore exclusivamente cache NuGet local exit 0, CPU 44/39, RAM 8040000/8026004 KiB, HEAVY=0, filtro do teste novo. xUnit FAIL esperado e processo exit 1, dois GET 200 no log, incluindo apos revogacao. Log stage11-catalog-session-red-20261223.log; PowerShell terminou ao receber stderr do xUnit (nao gravou marcador secundario de exit).
- GREEN 25720 adiado por HEAVY=2, nao compilou nem executou fixtures. GREEN 14924: CPU 25/31, RAM 8069900/8167992 KiB, HEAVY=0; Release -m:2, sem restore/rede, filtro RacInstrumentCatalogHistoryHttpTests|RacInstrumentCatalogTests. 13/13 aprovados (5 HTTP/unit da facade, 8 catalogo), zero falhas/ignorados, exit 0, 32,9223 s. O novo teste usa login real de fixture LocalDB GUID e seis mudancas confirmadas depois da autenticacao (revogacao, expiracao, role, desativacao, versao da senha, nome); atual/historico validos antes, cada alteracao retorna 401/no-store sem instrumento ou digest, contagem de linhas preservada.
- Log stage11-catalog-session-green-20261223.log SHA256 4FAB800F7AD6B51894B8294829013059859BAB02379766BB77B95BF78B8BED48. Consulta somente a contagem de metadados prefixada em master LocalDB (PID25120): FIXTURE_REMAINING=0. Nenhum banco RAC de desenvolvimento ou operacional, servico ou credencial real alterado.

11.01/11.19 continuam parciais. Regressoes focadas aprovadas; suite integral/deploy e homologacao operacional permanecem separados. Nao houve nova consulta CVM, mudanca de parser, fonte B3/FII/licencas/adaptadores, permissao real, ordem ou aprovacao independente.
