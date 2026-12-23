# Etapa 13 — consulta Web de prontidão declarada do modelo local

Incremento técnico da consulta owner-only na página /local-checklist-rehearsal.html,
não homologação de IA. Base API b55cb76. Nenhuma mudança no POST de ensaio,
configuração operacional, gateway, prompts ou autorização financeira.

- Botão inicialmente desabilitado, painel oculto e identidade administrativa
  (Administrator + canViewWallet) verificada antes e depois de cada consulta.
  Nenhuma chamada automática de readiness, retry ou inferência.
- GET literal /api/ana/local-checklist/readiness, sem query/body, CSRF 1, cookie
  RAC.Session único e canônico. O backend permanece a autoridade da sessão.
  Web e API preservam os flags de configuração desabilitados por padrão.
- Proxy com prazo total de 15 s, limite de resposta de 2 KiB, cancelamento
  vinculado ao cliente, no-store e JSON com conjunto exato de chaves/tipos,
  rejeitando extras, duplicados, combinações de status inválidas e metadados
  não canônicos. Não encaminha outros cookies, Authorization, identidade
  declarada, redirects ou erros brutos. Revogação/reload falha fechado.
- Exibe somente estado e nome canônico do modelo quando o servidor local
  declarou correspondência com a configuração (não prova identidade do
  servidor nem a autenticidade de seus pesos). Tokens externos são zero;
  inferência, qualidade, licença, atestação, execução e negociação não
  comprovadas/autorizadas. Aborta e apaga resultado em invalidation/pagehide.

## Evidência local

Testes usam exclusivamente Web real em loopback efêmero com backend de fixture,
e DOM sintético. Nenhuma consulta a Ollama real, dados privados ou produção.
RED: três testes falharam pela rota inexistente (404) e ausência do botão.
As regressões de POST permanecem na suíte, sem alteração do contrato de ensaio.
A avaliação de qualidade/licença e prontidão operacional permanece pendente.
GREEN: build Release com 0 avisos/erros; Node 12/12 (4 consultas novas e 8 regressões), prazo total/cancelamento de downstream verificados; exit 0. CPU 14/12%, RAM livre 9.78 GiB antes da compilação.
