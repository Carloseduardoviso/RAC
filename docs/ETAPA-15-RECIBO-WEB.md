# Etapa 15.22 - consumidor Web somente leitura do recibo mínimo Brain

Base ae426b6. O endpoint de recibos SQL owner-only já integrado (8d845b2)
permite GET de comparação e POST de captura explícita. Na base, Web expõe
o grafo departamental, mas não a comparação do recibo. Este incremento
não disponibiliza POST ou captura, nem altera ACL, schema ou fluxo operacional.

## Contrato

- Proxy Web dedicado somente GET literal
  /api/admin/brain/department-graph-receipt?departmentId=<canon>&limit=<1..500>.
  RawTarget estrito, sem aliases/duplicação/escape/extra/corpo; negar métodos
  de mutation, sem retry ou fallback. Apenas um cookie RAC.Session canônico;
  rejeitar duplicidade/ambiguidade e não encaminhar bearer, owner claims,
  outros cookies ou CSRF. API existente permanece autoridade.
- Resposta upstream application/json sem encoding e no máximo 8 KiB,
  prazo total 45 segundos desde envio até leitura completa, cancelamento
  caller-linked. Status 401/403 preservados sem corpo/headers upstream,
  falhas genéricas e no-store nos resultados selecionados. DTO exato em
  todos níveis, incluindo detecção de chaves duplicadas; scope corresponde
  ao solicitado, status NO_RECEIPT/MATCH/CHANGED e receiptChanged false,
  quatro flags false. current/receipt somente SHA256 uppercase/count/UTC:
  current.count <= limit, receipt.count <=500 (um recibo anterior pode ter
  mais membros que o limite atual sem revelar seus IDs), observed UTC válido,
  current recente, receipt não posterior ao current. MATCH exige digest e
  count iguais; CHANGED digest diferente; NO_RECEIPT exige null. Não comprova
  origem autêntica, autoridade ou homologação independente.
- Botão explícito "Comparar recibo" no painel Brain já existente. Usa
  departamento e limite canônicos, verifica sessão novamente, GET same-origin
  e no-store, não captura. Limpa evidência anterior para não misturar
  snapshots de consultas distintas; mostra current e receipt (digest/count/
  UTC), NO_RECEIPT sem inventar histórico, texto com status explícito.
  Valida novamente DTO no browser, textContent, expira em até um minuto
  da observação atual, cancela/limpa em alteração de filtros, página oculta
  via pagehide, falhas e bfcache. Nenhum token, storage ou efeito financeiro.
- TDD DOM e proxy HTTP loopback sintéticos, sem autenticação operacional.
  Não tocar na migração adotada no código, Graphify, configuração, DB
  operacional, runtime de negociação, deploy ou push.

A captura permanece apenas o endpoint explícito existente; a Web não expõe
mutação nesta rodada. O incremento sustenta 15.22/25 parcialmente, não
comprova 100% da etapa 15 nem histórico de membros.

## Resultado efetivo

- RED DOM: nove testes, cinco existentes aprovados e quatro novos falharam pela ação/estado de comparação ausentes, DOM_EXIT=1. Restore offline e Release baseline exit 0; RED HTTP fixture esperava 200, retornou 404, HTTP_EXIT=1. Log stage15-receipt-web-red-20261222.log.
- GREEN inicial: build Release exit 0 (zero erros/avisos), dez testes DOM/HTTP aprovados, zero falhas/ignorados, NODE_EXIT=0, 46,718s, incluindo prazo total interrompendo stream de 52s e cancelamento do caller. Log stage15-receipt-web-green-20261222.log.
- Revisão adicional: Date.parse arredonda observações de sete casas para milissegundos; um recibo posterior de um tick poderia parecer simultâneo na validação DOM. RED específico reproduziu renderização indevida, NODE_EXIT=1, log stage15-receipt-web-precision-red-20261222.log. Correção normaliza UTC em sete casas para ordenação lexicográfica e recusa data default, mantendo Date.parse apenas para validade e expiração. Novo DOM 10/10 aprovado; proxy já compara DateTimeOffset com precisão total e recebeu fixtures de tick/default.
- Regressão final: build Debug, Homologation e Release exit 0, todos os 59 testes Node Web aprovados, zero falhas/cancelados/ignorados, NODE_EXIT=0, 202,957s, execução serial. Inclui 10 DOM Brain, proxy receipt novo e regressão de rotas/painéis existentes, University e Edge. Log stage15-receipt-web-regression-20261222.log.
- Revisão de segurança: proxy dedicado somente GET literal, valida RawTarget/body, encaminha exclusivamente cookie RAC.Session canônico e recusa nome duplicado/ambíguo. API continua autoridade; sem encaminhar bearer, owner claims, outros cookies, CSRF ou Set-Cookie retornado. DTO exato, timestamps/digests/counts/relação current-receipt coerentes, rejeição de chaves desconhecidas/duplicadas e receiptChanged/flags true. Respostas selecionadas no-store, códigos 401/403 preservados, falhas genéricas, máximo 8KiB e deadline 45s inclusive corpo, cancelamento, sem dados parciais ou retry. Nenhuma rota POST de captura Web.
- Interface: comparação exige clique explícito e nova verificação owner; renderiza somente data validada via textContent. NO_RECEIPT/MATCH/CHANGED distintos, prova declarada não aprovação de origem. Limpa grafo anterior antes de comparar e recibo antes de consultar grafo, input change/pagehide/expiração/falha limpam resultados, bfcache revalida sessão. Sem dados privados, IDs históricos, token ou armazenamento local.
- Entrega técnica parcial 15.22/25, não homologação integral de 15. Não houve consulta de dados reais, captura de recibo operacional, Graphify, migration operacional, deploy, push ou operações financeiras. Captura continua endpoint explícito API, não habilitada pela Web.