# 20.25 - Scorecard financeiro sintetico (29/12/2026)

RacSyntheticFinancialScorecard apresenta linhas de saldo e resultado por ambiente, carteira, estrategia, moeda e periodo ficticios. Aritmetica em unidades monetarias menores: saldo inicial + aportes - retiradas + resultado bruto - custos = saldo final. Movimento externo e resultado liquido permanecem separados.
Escopo esperado explicito; lacunas, conflitos, falta de reconciliacao declarada ou saldo inconsistente bloqueiam todos os resultados. Sem soma de moedas/carteiras, dados reais, aconselhamento, ordens ou alteracao do runtime.

## Evidencia
RED: classe ausente (CS0234/CS0246). GREEN: 31/31 testes aprovados (5 novos, 26 regressao de CSV, calendario e caixa patrimonial). Cinco avisos anteriores em suites nao alteradas, sem falhas.

## Limite
Verificacao aritmetica de declaracoes artificiais validada. Fonte ledger reconciliada real, painel Web e integracao integral ainda nao comprovadas; ID parcial.
