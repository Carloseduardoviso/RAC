# Etapa 08.16.05.17.08 - Validacao sequencial e cancelamento concorrente

Regressao do commit anterior: 903 aprovados, 6 ignorados, zero falhas (909 total), em 11,41 minutos, com xUnit.ParallelizeTestCollections=false e xUnit.MaxParallelThreads=1.
A causa individual das 84 falhas paralelas nao foi isolada.
Correcao: cancelamento individual decrementa somente uma execucao; parada global permanece separada.
Validacao isolada da correcao: 12/12 aprovados, zero avisos e erros de compilacao.
A regressao completa nao inclui a nova correcao. Sem implantacao ou autorizacao de trading.
