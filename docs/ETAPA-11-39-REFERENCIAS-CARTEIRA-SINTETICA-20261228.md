# 11.39 - Comparacao consultiva de referencias sinteticas (28/12/2026)

- Sete observacoes declaradas: capital em unidade ficticia; concentracao, setor, perda, risco, reserva e rotatividade em percentuais ilustrativos.
- Exibe as referencias locais e globais ficticias e a mais restritiva: minimo nos tetos e maximo no piso de reserva. Observacao ausente permanece desconhecida e igualdade fica dentro da referencia.
- Rejeita conjuntos incompletos, duplicados, valores fora do intervalo e identificador sem prefixo SYNTH_. Resultado descritivo, nao constitui decisao de risco ou autorizacao operacional.
- 20/20 testes aprovados (4 novos, 16 regressoes) em Release: RacSyntheticPortfolioReferenceReviewTests, RacSyntheticExposureReportTests, PaperRiskDiagnosticsTests, RacSyntheticPortfolioRegistryTests. RED falhou por tipo ausente; GREEN exit 0; cinco avisos preexistentes em outras classes.
- Escopo parcial: valores declarados e nao estatisticas calculadas a partir de contas reais; sem persistencia de politicas ou integracao API/Web, controles ativos, ordens, operacoes financeiras e migrations. Nenhum aceite integral.