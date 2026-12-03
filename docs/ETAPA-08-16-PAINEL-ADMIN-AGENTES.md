# RAC — Painel administrativo de credenciais dos agentes (03/12/2026)

Host oficial: DESKTOP-MI73RHO. Escopo: gerenciamento administrativo de credenciais, sem habilitar ordens, Testnet ou compartilhamento.

## Implementacao
- Nova pagina `/agent-admin.html` e link "Agentes" visivel somente ao usuario que recebe `canViewWallet` (Administrador).
- `GET /api/admin/agents`: exige politica `RacWalletOwner`, mostra id/nome/papel/estado e metadados da credencial vigente sem token ou hash, `Cache-Control: no-store`.
- Emitir credencial de um dia via `POST /api/agents/{id}/credentials`; token apresentado uma vez no navegador, em memoria e sem localStorage. Emissao exige conta de administrador e cabeçalho CSRF.
- Revogar via `DELETE /api/agents/{id}/credentials/{uuid}` com sessao de administrador e cabeçalho CSRF. Proxy web permite apenas ana/rebeca/carlos e UUID em formato D.
- O painel desabilita emissao enquanto estado nao for ACTIVE. A API preexistente aceita REGISTERED para emissao, mas nao para autenticacao — esse comportamento nao foi alterado aqui.
- A pagina nao ativa estados, nao habilita execucao de ordens e nao suspende bloqueio de risco.

## Testes
- Novo teste HTTP de administrador e operador com banco LocalDB descartavel: acesso anonimo 401, operador 403, administrador 200; emissao, autenticacao separada, memoria individual, protecao CSRF no DELETE, revogacao e recarga da API em nova instancia. Retorno a REGISTERED e zero Orders/TestnetOrders no banco de teste.
- Bateria direcionada com este teste e os de seguranca anteriores: 6 aprovados, 0 falhas, 0 ignorados.
- Scripts JS revisados com `node --check`; API e Web compilaram sem avisos/erros.

## Pendencias
- Homologacao efetiva no banco principal: Ana/Rebeca/Carlos ainda REGISTERED, credenciais nao emitidas e Testnet desligada antes da publicacao.
- Nao interpretar a pagina como autorizacao para ativar agentes ou enviar ordens. Ativacao operacional temporaria e retorno seguro exigem fluxo humano autorizado, preflight e plano de recuperacao.
- Validar no navegador que a pagina abre com a sessao de administrador ja autenticada.
