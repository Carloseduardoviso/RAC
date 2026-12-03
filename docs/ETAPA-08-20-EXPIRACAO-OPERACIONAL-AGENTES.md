# Etapa 08.20 - Expiracao automatica de agentes (homologacao operacional)

Data: 03/12/2026. Host: DESKTOP-MI73RHO. Ambiente: rac-isolated, banco RAC_Isolated.

## Evidencia operacional

- Usuario administrador ativou Ana, Rebeca e Carlos pelo painel por cinco minutos e emitiu uma credencial temporaria para cada um.
- SQL confirmou os tres agentes ACTIVE e tres credenciais emitidas durante o periodo, sem expor tokens ou hashes.
- Processo de consulta programada PID 29504 completou com exit code 0 e confirmou em 2026-12-03 21:19:47Z que os tres agentes voltaram a REGISTERED e que as tres credenciais foram revogadas automaticamente.
- Revogacao e HOMOLOGATION_STOP: Ana 21:19:22.4896517Z; Carlos 21:19:32.5666708Z; Rebeca 21:19:32.5788118Z. Expiracoes originais respectivamente 21:19:21.6511106Z, 21:19:24.1834724Z e 21:19:25.9751252Z.
- Nova verificacao em 21:22:42Z confirmou novamente REGISTERED para os tres e revogacao das tres credenciais.
- Contagem de Orders permaneceu em 4, TestnetOrders em 0 e TestnetExecutionStates.Enabled em 0.
- API, Web e SQL Server estavam saudaveis, outros containers online.

## Limites do escopo

- Nao houve negociacoes financeiras nem emissao de tokens adicionais neste procedimento.
- Autenticacao real com bearer e isolamento de memoria de cada agente nao foram exercitados nesta homologacao operacional: testes automatizados ja cobrem tais fluxos, mas isto nao substitui a verificacao operacional autenticada.
- Nenhuma credencial em claro foi capturada ou persistida nesta documentacao.
