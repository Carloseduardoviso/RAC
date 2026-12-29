# 40.01 - Metricas descritivas sinteticas (29/12/2026)

Implementacao isolada: RacSyntheticReturnMetrics, sem integracao operacional.
Entrada: 2 a 366 retornos diarios pareados ficticios, datas consecutivas, retorno liquido ja declarado e referencia livre de risco diaria explicita. Modo SYNTHETIC_ONLY.
Retorno composto e drawdown a partir de patrimonio unitario; Sharpe com desvio amostral dos excessos; Sortino com raiz da media dos excessos negativos ao quadrado sobre todos os periodos; beta por covariancia/variancia e alfa de Jensen por intercepto dos excessos. Valores fracionarios (nao percentuais), nao anualizados. Denominadores nulos ficam sem valor; perda total nao reaparece.
Sem dados reais, recomendacao, selecao de estrategia, ordens, credenciais, permissoes ou alteracao do runtime.

## Evidencia
Teste escrito primeiro: compilacao RED CS0246 (classe inexistente). Primeira execucao GREEN teve 31/32 aprovados; assert de Sharpe arredondado na fronteira de precisao decimal; referencia numerica recalculada independentemente, sem mudar a formula.
Reexecucao: 32/32 aprovados, seis testes novos de RacSyntheticReturnMetricsTests e 26 de suites PaperPerformanceMathTests, RacSyntheticPortfolioBenchmarkTests e ResearchExperimentReplayTests. Compilacao com cinco avisos preexistentes de nulidade/analisador nos testes University, LocalChecklist e InstrumentCatalog; nenhum erro.

## Limite
Calculadora e testes isolados validados; derivacao dos retornos a partir do ledger reconciliado, integracao API/Web, benchmark externo e consolidacao multiativo integral ainda nao testados. O ID permanece parcial; nao houve homologacao integral nem suite operacional completa.
