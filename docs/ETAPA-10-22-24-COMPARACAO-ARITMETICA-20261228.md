# 10.22/10.24 - Comparacao aritmetica de exemplos ficticios

Data: 2026-12-28. Base 0643807.

## Entrega
A pagina de previa mostra dois exemplos inventados de compra e venda,
em BRL, com quantidade igual, precos bid/ask e custos declarados.
Calculo em centavos inteiros: spread ja presente no preco de cada
lado, taxa e desvio adicionados uma vez. Apresenta referencia
matematica menor custo/maior receita e quantidade de empates, sem
escolher conta ou emitir recomendacao. Valores ausentes, idade acima
do limite ficticio, profundidade, saldo/inventario hipoteticos
insuficientes e moeda divergente impedem o total. Sem FX inferido.
As fontes tem identificadores EXEMPLO e dados fixos no navegador.
Nenhuma API, adaptador, conta, corretora, persistencia, motor,
credencial, permissao ou ordem conectados.

## Evidencias
- RED: modulo de simulacao inexistente, exit 1.
- GREEN: 17/17 testes Node (6 novos e 11 regressoes), exit 0.
- Casos: compra/venda, custo bruto versus liquido, moeda,
  dado ausente, idade, profundidade, saldo/inventario, empate,
  fontes ficticias limitadas e renderizacao em DOM.
- Suite integral, navegador real e teste operacional nao reexecutados.

## Limites
10.22 e 10.24 continuam parciais: comparacao de exemplos fixos,
nao precos executaveis nem contabilidade multicorretoras.
10.23 continua pendente: nenhuma integracao com roteador operacional,
reserva, conciliacao de ordem, risco ou fallback.
10.25 ainda exige homologacao independente e integrais em PAPER/Sandbox.
Nenhuma operacao financeira, migration, deploy ou modificacao de risco.