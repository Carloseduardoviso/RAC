# Conciliacao de posicoes multiativos ficticias

RacSyntheticPortfolioPositionReview compara declaracoes esperadas e extratos tipados de posicoes ficticias por conta, instituicao, ativo e moeda, vinculados ao cadastro de carteiras existente. Exige cobertura das carteiras ativas, data declarada igual, revisao de cadastro nao posterior, identificadores ficticios, limites e classificacao coerente. Distingue extrato ausente, posicao ausente, inesperada, divergente e conciliada. Extrato explicitamente vazio e separado da ausencia.

Quando todas as contas do grupo carteira/moeda estao conciliadas, agrega quantidades por ativo, custo, valor marcado declarado e diferenca nao realizada; sem misturar unidades de ativos ou moedas. Subtotais por classe nao somam quantidades de ativos distintos. Qualquer divergencia ou ausencia impede totais parciais do grupo afetado; demais grupos independentes permanecem disponiveis. Digest canonico preserva declaracoes, vinculos, revisoes e divergencias, sem afirmar autenticidade. Nao calcula resultado realizado ou precos externos, nao representa custodia e nao autoriza operacoes.

- Regressao inicial 36/36 .NET direcionados (8 novos de posicoes), zero falhas/ignorados e cinco avisos anteriores; reteste com subtotais de classe 36/36 aprovado, zero falhas/ignorados (mesmos testes).
- Evidencia parcial ampliada: 11.11, 11.36, 11.40, 11.44, 11.48. Sem importacao autorizada de extrato real, persistencia das posicoes, API/Web ou combinacao de caixa e posicoes ponta a ponta, execucao real, conciliacao de fills ou aceite independente.
- CI GitHub 1e633fca e 4b258971 confirmados como success pela API publica via Desktop Commander; CI da base ed453477 ainda em andamento no momento da verificacao.

Sem operacoes financeiras reais, migrations operacionais, deploy ou mudanca de flags.
