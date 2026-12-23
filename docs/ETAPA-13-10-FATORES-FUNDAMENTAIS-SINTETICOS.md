# 13.10 — indicadores fundamentalistas declarativos, experimento sintético
Base 2e74a45. Reuso da auditoria temporal de demonstrativos RacFundamentalPanelAudit (28.02/03), identidade/catálogo (11) e gates independentes 07/21/29. Sem duplicar estratégias momentum/reversão já mapeadas. Somente código local sem IO.

## Escopo e contrato
RacFundamentalFactorResearch.Build recebe os mesmos insumos brutos do painel, não um relatório fornecido pelo usuário: sempre recompõe o snapshot point-in-time e o fingerprint pela auditoria existente. Roster exclusivamente fictício, símbolo canônico prefixado SYNTH. Mantém toda a população esperada em ordem canônica de identidade, sem ranking. Se uma linha não é comparável, toda a visão abstém dos cálculos e preserva achados por membro; não remove o ativo faltante, nem empresta campo/revisão anterior. Uma correção indisponível no cutoff não influencia nenhum valor ou hash.

Definições versionadas fixas, resultados dimensionless, nunca percentual arredondado nem imputação:
- REVENUE_GROWTH = (receita atual - anterior)/receita anterior.
- NET_MARGIN = lucro líquido atual/receita atual.
- OPERATING_CASHFLOW_MARGIN = caixa operacional atual/receita atual.
- RETURN_ON_AVERAGE_BOOK_EQUITY = lucro líquido atual / média aritmética entre patrimônio atual e anterior, ambos positivos.
- CASH_CONVERSION = caixa operacional atual/lucro líquido atual, somente lucro positivo.
- DIVIDEND_GROWTH = (dividendos atuais - anteriores)/dividendos anteriores.
- DIVIDEND_PAYOUT = dividendos atuais/lucro líquido atual, somente lucro positivo.

Denominador zero ou negativo é indefinido (DENOMINATOR_NONPOSITIVE); denominador positivo menor que centavo em BRL/unidades (ou qualquer patrimônio subcentavo) abstém (DENOMINATOR_SUBCENT), em vez de overflow/razão economicamente duvidosa. Resultado válido tem status DECLARED_RATIO. Perdas e caixa operacional negativo não são normalizados; dividendos zero não equivalem a ausência. Métricas de valuation, momentum e desempenho de mercado não são calculadas (preço, número de ações, eventos corporativos, séries, benchmark e fonte autorizada ainda pendentes). Nada de classificação, exposição, posição, ponderação, ordem, recomendação, inferência de retorno ou alteração de risco. Hash liga versão, fingerprint do painel e projeção ordenada das razões/ausências; não autentica origem, independência, custódia, revisão humana ou desempenho.

## Próximas lacunas 13.07/08/11
- 13.07: aprendizado por reforço isolado com ambiente e recompensa sintética, budget/seed/versionamento pré-declarados, sem otimizar carteira real. Validação prospectiva e revisão independente continuam exigidas.
- 13.08: genealogia/versionamento e evolução de hipóteses via catálogo permitido, busca determinística limitada e holdout fechado; laboratório, custódia/provas de independência pendentes.
- 13.11: cadastro temporal de setor/classe e composição histórica (identidade de emissor, eventos e fontes autenticadas), turnover e custos, critérios de abstenção; nenhum cálculo de rotação operacional neste incremento.


## Evidência técnica local (23/12/2026)
- Isolado Stage13-FactorResearch (base 2e74a45), cache NuGet local, Release .NET 10, paralelismo limitado -m:2.
- RED PID 15152: restore 0, compilação exit 1, CS0246 esperado por classe inexistente, testes escritos antes do código.
- GREEN PID 33356: exit 0, 32/32 aprovados (7 novos testes fundamentais, 25 regressões selecionadas de painel/catálogo), 5,2767 s de execução. Sem chamadas externas, base de dados, preço de mercado, execução financeira ou autorização.
- Revisão local: auditoria de base assegura limites de montantes e unidade contábil; denominadores menores que 0,01 abstêm; seleção temporal, dados conflitantes e ausência são preservados; retorno somente valores descritivos em população fictícia.
- Homologação integral 13.10 permanece pendente: pesquisa independente e universo/fontes autenticados, validação fora de amostra, fatores de valuation/mercado e comparabilidade de custos. A evidência sintética não prova rentabilidade, adequação financeira nem autorização de carteira.
