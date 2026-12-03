# RAC - Etapa 08.18 - Homologacao temporaria administrada

Data: 03/12/2026. Host de desenvolvimento: DESKTOP-MI73RHO.

## Escopo implementado
- Rotas administrativas `POST /api/admin/agents/{id}/homologation/start` com `{ "minutes": 5 }` (aceita 1 a 15 minutos) e `POST /api/admin/agents/{id}/homologation/stop` com `{}`.
- Apenas `ana`, `rebeca` e `carlos`, com papeis esperados, entram em homologacao. Requer sessao de administrador e cabecalho `X-RAC-CSRF: 1`.
- Transicao `REGISTERED -> ACTIVE -> REGISTERED` auditada em `rac.OrganizationLifecycle` append-only e serializada com o mesmo lock SQL das credenciais.
- Inicio registra prazo no evento `HOMOLOGATION_START:<UTC>`; nova ativacao sobre `ACTIVE` e bloqueada. O inicio revoga credenciais antigas, impedindo que uma nova janela herde tokens anteriores.
- Emissao das credenciais dos tres agentes exige prazo vigente e estado ACTIVE. O vencimento da credencial nao ultrapassa o fim da homologacao.
- Autenticacao Bearer valida o evento de lease vigente; expiracao desativa o token imediatamente, mesmo com API reiniciada.
- Encerramento explicito revoga todas as credenciais ainda nao revogadas e restaura REGISTERED em transacao SQL.
- Worker da API verifica expiracoes a cada 10 segundos e chama encerramento seguro, incluindo apos reinicio.
- Painel Web ganha botoes para ativacao temporaria de cinco minutos e encerramento/revogacao por agente.
- Allowlist do proxy limita as rotas administrativas aos tres identificadores e as acoes start/stop; endpoints de agentes nao sao liberados no proxy.
- `tradingAuthorized=false` nos retornos. Nenhuma ordem nem flag de Testnet/Spot e ativada por estas rotas.

## Restricoes
- A implantacao no Docker operacional e a homologacao com sessao real sao etapas distintas e ainda precisam ser verificadas.
- O lease nao autoriza Binance, Testnet, ordens reais nem mudanca das politicas financeiras.
- Segredos Bearer nunca devem constar em logs, screenshots, chat, Git ou documentacao.
- Esta etapa nao substitui aprovacao de trading; o uso autorizado e exclusivamente para homologacao de identidade/memoria.
