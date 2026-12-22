# Etapa 12 - Inventario tecnico e primeiro incremento de crescimento de capital

Data: 2026-12-22. Referencia: ETAPA-12-CRESCIMENTO-CAPITAL.md e RAC-MASTER-PLAN.md. Todos os requisitos formais permanecem sem homologacao integral; a tabela separa componentes reais localizados de lacunas. Nenhum checkbox mestre alterado.

| ID | Componente existente/reutilizavel | Lacuna |
|---|---|---|
| 12.01 | RafaelCapitalAnalysis, RafaelCapitalGrowth, PaperLedgerAssessment, RacTreasuryPlanning; novo RacCapitalReinvestmentPlanning | Integracao auditada de capital, contas, fontes e oportunidades com aceite independente |
| 12.02 | RafaelCapitalGrowth, RacFinancialGoalPlanning; novo opt-in/reserva e teto de lucro realizado | Custodia de proventos, politicas reais, aprovacao e acompanhamento de resultados |
| 12.03 | RafaelCapitalDistribution, RafaelAllocationCapacity, SamuelLiquidityCapacity | Alocacao auditada entre corretoras/classes/contas/agentes e veto autenticado |
| 12.04 | ResearchExperimentPlan, ResearchExperimentReplay, ResearchExecutionManifest, ResearchHypothesisBacklog | Integracao operacional do laboratorio, validacao prospectiva e reproducoes independentes |
| 12.05 | RacCollectiveMemoryReview, ResearchLeadershipReview e modulos de memoria | Medicao e deteccao de drift, revisao e governanca integrada de versoes |
| 12.06 | GabrielStrategyRanking: amostra, custos stress, media liquida, drawdown e volatilidade | Ranking champion/challenger completo, Sharpe/Sortino e benchmarks robustos independentes |
| 12.07 | ResearchMarketRegime: UP/DOWN/SIDEWAYS, RSI, MACD, EMA, ATR | Liquidez, incerteza e abstencao por regime validada |
| 12.08 | RebecaNewsCalendar, RebecaNewsEvidence | Serie macroeconomica point-in-time, proveniencia/licencas e qualidade verificadas |
| 12.09 | ResearchForecastCalibration, ResearchDecisionAbstention | Modelos e baselines fora da amostra com custodia e verificacao independente |
| 12.10 | RacFinancialGoalPlanning: cenarios hipoteticos deterministas | Monte Carlo/bootstrap temporal e risco de ruina com sensibilidade; nao demonstrado neste incremento |
| 12.11 | RafaelCapitalDistribution e RacTreasuryPlanning | Otimizacao robusta integrada a carteira multiativo (12.11/etapa 11), correlacoes e restricoes |
| 12.12 | PaperRisk, PaperRecoveryRiskAssessment, novo teto e reserva consultivos | Reserva operacional autorizada e monitoramento de protecao independente |
| 12.13 | IndependentResearchDeterioration, PaperStopRecovery | Recuperacao sem martingale com revisao e retreinamento homologados |
| 12.14 | PaperExecutionAudit, ResearchCustodyTrustManifest, ResearchAbstentionAudit | Auditoria integrada autenticada, segregacao e custodia completa |
| 12.15 | PaperLedgerAssessment, PaperLiquidityStressAudit, SamuelLiquidityAnalysis | Contabilidade de todos os custos e tributos por conta/classe, beneficio incremental |
| 12.16 | ResearchEngineCatalog, IndependentResearchFreeze, RacResearchPromotionGate | Champion/challenger prospectivo, aprovacao e rollback operacional auditados |
| 12.17 | RacSpotPortfolioService, rotas de diagnostico PAPER e dossier de risco | Dashboard de crescimento integrado por modo/conta, benchmarks, custos e alertas |
| 12.18 | PaperLiquidityStressAudit, estudos de saida/liquidez e recuperacao | Matriz integrada de crises, gaps, correlacoes, falhas e perdas prolongadas |
| 12.19 | MonthlyWalkForwardResearch, PaperStage04Readiness, testes de recuperacao/custodia | Homologacao integrada genuina e prospectiva; nao substituir a janela V2 |
| 12.20 | RacResearchPromotionGate, ResearchDecisionAbstention | Aceite humano separado por estrategia/conta, monitoramento e reversao autorizados |

## Incremento 12.01/02/12

RacCapitalReinvestmentPlanning integra politicas existentes, sem replicar a tesouraria ou o projetor da etapa 14. Avaliacao consultiva de **uma conta PAPER BRL**: posicao marcada nao e caixa liquidado; reconcilia fills fechados, lucro realizado liquido, custo das posicoes abertas inclusive taxas de entrada, equity gravada e aportes. Ledger sem trades fechados, inconsistente, timestamps futuros ou dados de caixa obsoletos/divergentes bloqueiam a proposta.

Reusa RacTreasuryPlanning para descontar reservas e compromissos. Piso configuravel representa reserva TOTAL, sem descontar duas vezes a reserva ja registrada. Reusa RafaelCapitalGrowth para limitar o reinvestimento ao menor de lucro liquido total e lucro realizado positivo, caixa e percentual opt-in; adicionalmente exige caixa liquidado livre apos compromissos e reserva, arredonda para baixo em centavos e respeita o bloqueio existente de PaperRisk. Recusa opt-out, risco bloqueado e ausência de parecer independente declarado, sem autenticar parecer ou alterar limites.

Projecao opcional reusa RacFinancialGoalPlanning com capital inicial estritamente limitado ao teto analisado, cenarios negativos explicitamente presentes, custos, inflacao e aportes futuros hipoteticos separados do lucro. A capitalizacao deste modelo e ilustrativa, nao significa opt-in futuro automatico, movimentacao, reserva efetivada, promessa de retorno ou risco ampliado. Ausencia de teto ou bloqueio impede projetar reinvestimento. Digests de evidencia incluem dados, tesouraria, politica e premissas declaradas; nao comprovam custodia, completude ou identidade independente.

Proventos reais, impostos e contas de outras classes/instituicoes nao sao inferidos da ledger PAPER. Nenhuma transferencia, alocacao, ordem real/Testnet, ativacao financeira, mudanca de risco, API privada, credencial, schema/migration ou deploy. Flags de trading, transferencia, aumento de risco, retorno garantido e autenticacao independente sao sempre false.

## Evidencia

TDD RED: RAC-Stage12-RED.log, exit 1, CS0246 por ausencia de RacCapitalReinvestmentPlanning.
- Primeira compilacao GREEN revelou CS7036 na fixture por argumento moeda ausente em RacTreasuryCommitment; fixture corrigida para BRL. CPU guard 80% adiou retomada; nova execucao iniciou a 52%, sem alterar codigo de producao.
- GREEN final RAC-Stage12-GREEN2.log: Release -m:2, 19/19 aprovados (5 novos e 14 regressoes existentes, incluindo LocalDB descartavel), zero falhas/ignorados, exit 0. Nenhuma suite geral concorrente. Integracao futura deve limitar e validar entradas/projecoes antes de expor a API.
