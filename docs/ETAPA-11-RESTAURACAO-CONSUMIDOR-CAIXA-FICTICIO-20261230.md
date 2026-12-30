# Restauracao de caixa ficticio ligada ao consumidor de conciliacao

ExportReviewJson do RacSyntheticPortfolioCashSnapshot envia o relatorio produzido pela conciliacao validada na criacao ou replay canonico do snapshot, usando o mesmo serializador de RacSyntheticPortfolioCashReview.ExportJson. Nao recebe relatorio arbitrario nem consulta cadastro atual apos restauracao. Destino existente e recusado; snapshot imutavel permanece idêntico.

Teste reproduz byte a byte a amostra docs/fixtures/portfolio-cash-review-v1.json apos Load, que o painel local consome. Novas versoes do cadastro nao alteram o export anterior; grupos BRL/USD continuam separados, indisponivel e zero nao se confundem, divergencia e conta ausente preservadas. Edge le essa amostra existente, nao um banco operacional. Nenhum upload, custodia ou autoridade comprovada.

IDs de expansao com evidencia parcial ampliada: 11.11, 11.35, 11.36, 11.44, 11.45, 11.48. Persistencia e consumo de arquivo ficticio integrados; SQL descartavel, API operacional, posicoes por ativo e homologacao independente continuam pendentes.

RED: compilacao falhou pela ausencia de ExportReviewJson (CS1061). GREEN: 60/60 .NET direcionados (4 novos, zero falhas/ignorados, cinco avisos existentes), 6/6 Node e 1/1 Edge real em tres viewports. Suite CI completa a confirmar.

Limites: dados ficticios e streams novos somente; sem acesso a corretoras, ordem, transferencia, deploy, migration ou operacao financeira real.
