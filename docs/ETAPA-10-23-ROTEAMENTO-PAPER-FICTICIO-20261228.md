# 10.23 - Integracao de roteamento PAPER com fixtures ficticias

Data: 2026-12-28. Base f132479.

## Entrega
RacPaperRoutingSimulation, componente de ensaio exclusivamente em
memoria com fontes EXEMPLO_A a EXEMPLO_Z, dados inteiramente ficticios.
A comparacao usa bid/ask ja contendo spread, taxa e desvio declarados
por unidade (centavos inteiros); nenhuma conversao de moeda presumida.
Na mesma secao critica, revalida moeda BRL, idade maxima ficticia de
60s, profundidade, saldo/inventario sinteticos, veto de risco declarado
e quantidade. Empate nao seleciona fonte: exige revisao. Uma chave
idempotente preserva payload e recibo; payload distinto nao reutiliza.
A reserva retira saldo/inventario e profundidade da disponibilidade
local. Resultado ambiguo mantem a reserva e impede novos roteamentos
da fixture ate reconciliacao. Confirmacao final parcial libera somente
remanescente; final cancelado libera inteiro. Repeticao final nao
duplica lancamento, conflito e rejeitado. Nenhuma autorizacao real.

## Evidencias
- RED: CS0234/CS0246 (componente inexistente), exit 1.
- GREEN Release **22/22** (9 novos e 13 regressoes), exit 0,
  zero falhas/ignorados, cinco avisos preexistentes.
- 9 testes cobrem comparacao e reserva exclusiva, replay/conflito,
  veto e dados invalidos, empate, parcial, ambiguidade sem fallback,
  venda, concorrencia de oito solicitacoes e fronteira ficticia.
- Regressao Web 17/17, exit 0 (mesmos testes anteriores, sem somar
  recortes sobrepostos). Ambiente API/Web/SQL continuou healthy,
  RealOrdersEnabled=false e TestnetOrdersEnabled=false observados.
- Nenhuma chamada a corretora, SQL, carteira, credencial, adaptador,
  motor operacional, runtime, ordem ou configuracao alterada.

## Limites
10.23 tem evidencia tecnica parcial na integracao interna ficticia,
nao roteador operacional. Sem persistencia duravel, cotacao real,
identidade de conta, reserva contabil operacional, risco independente,
adaptador/ordem, reconciliação externa ou fallback real.
10.22/10.24 continuam parciais; 10.25 ainda requer ensaio integrado
PAPER/Sandbox e aceite independente. Nenhum checkbox marcado.