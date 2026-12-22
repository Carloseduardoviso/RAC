# Etapa 12.17 - Painel Web de resumo de capital PAPER somente leitura

Base 9ffbb24; endpoint owner-only 9b2d197. Complementa leitor e API, nao altera fonte do ledger, schema, auth, risco ou limites. Owner permanece gate da API (Administrador unico habilitado do singleton PAPER, nao propriedade persistida).

## Escopo

- Proxy RAC.Web Program: GET somente /api/admin/paper/capital-review literal, RawTarget exato, sem query, corpo ou Transfer-Encoding. Nao usar HashSet case-insensitive, nao admitir aliases, subpaths ou metodo mutativo. Encaminhar apenas cookie RAC.Session existente, sem identidade externa/credencial, sem adicionar parametro. Respostas no-store; 401/403 reais do backend preservados. Nenhuma chamada a corretora.
- Nova pagina paper-capital-review.html e script independente paper-capital-review.js, link owner na nav index/app (ocultar quando nao Administrator/canViewWallet; apenas UX, nao autorizacao). Script verifica /api/auth/me a cada consulta antes do GET owner-only; API final continua autoridade, inclusive multiplos admins, desativacao, logout e sessao expirada. Sem formulario, projecao, recomendacao, comando financeiro, mutacao ou consulta privada REAL.
- DTO allowlist estrita PAPER/BRL, status conhecido, flags false, ledgerReconciled e datas coerentes com recorte do servidor. Mostra exclusivamente caixa/aportes/lucro liquido/taxas/contagens virtuais reconciliados, referencia temporal e estado de risco declarado. Se ausente, defasado, inconsistente, status/forma incompativel ou falha 401/403/503, limpar e ocultar valores. Bloqueio de risco pode conviver com metrica historica reconciliada, nunca autoriza reinvestir. Mantem rotulos locais, textContent e valores formatados, nenhum corpo de erro exibido. No-store e same-origin, sem cache local, sem reenviar automaticamente em falha, refresh somente GET. Pagehide limpa resultados e invalida resposta em voo; pageshow restaurado verifica sessao antes de exibir dados novos.
- Nenhum segredo/saldo/posicao individual ou identificador de dono. Nenhuma projetacao, teto de reinvestimento, validacao fiscal ou aprovacao. Nenhuma mudanca API/auth/session ou deploy.

## Verificacao prevista

TDD RED DOM por arquivo inexistente e proxy real retorna 404 antes da rota. GREEN DOM VM com respostas sinteticas: owner, anonimo, operador, negacao de refresh, DTO estranho/REAL/flags inconsistentes, valores/datas invalidos, risco bloqueado, pagehide/bfcache e somente GET. Proxy Web compilado executado exclusivamente loopback porta efemera contra backend fixture sem credencial real: 401/403/200 e no-store; rejeita query, corpo, TE, alias/escapes, todos os metodos mutativos, nao encaminha headers de owner/auth forjado ou cookie extra. Nenhum banco, API real, credencial ou rede externa. Regressoes Web existentes conforme guard. Slot autorizado; evidencias abaixo.

## Pendencias

Ownership persistida multi-admin, fonte autenticada de extratos/revisao, homologacao em ambiente autorizado e ponte para dashboard ampliado. Etapa 12.17 permanece parcial; nenhum checkbox mestre alterado.

## Evidencias locais

- RED DOM ENOENT script, NODE_DOM_EXIT=1, RAC-Stage12-Web-RED.log. Build baseline Release 0 avisos/erros, 3,38s; RED proxy Web real retornou 404 em vez de 401 esperado na rota ainda inexistente, NODE_PROXY_EXIT=1, RAC-Stage12-Web-PROXY-RED.log.
- GREEN Release Web -m:2, 0 avisos/erros, 3,66s DOTNET_EXIT=0, RAC-Stage12-Web-BUILD.log. 5/5 novos (4 DOM +1 proxy real loopback), 0 falhas/ignorados, NODE_EXIT=0, RAC-Stage12-Web-GREEN.log.
- Primeira regressao 14/16, 2 falhas web startup sem executar os cenarios: department-panel exige bin/Homologation e scientific-proxy exige bin/Debug existentes; foram geradas ambas configuracoes sem alterar testes. Builds Homologation (3,13s) e Debug (3,01s) 0 avisos/erros, exit 0, RAC-Stage12-Web-REGRESSION-CONFIG-BUILD.log.
- Regressao final Node serial: 16/16 (5 novos +11 regressoes), 0 falhas/ignorados, 7,792s, NODE_EXIT=0, RAC-Stage12-Web-FINAL2.log; guard CPU 35%/25%, RAM livre 10,55/10,31 GiB, sem testhost. Inclui broker-admin, department, scientific proxy e succession-preview. Sem suite .NET integral.
- Todos os valores de teste sao virtuais declarados; Web executado apenas em loopback porta efemera e backend falso, cookie ficticio, nenhum DB/API operacional, nenhum deploy, credencial real ou chamada externa. Nenhum checkbox mestre alterado.
