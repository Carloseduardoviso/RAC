# Etapa 12 — Inteligência evolutiva e crescimento de capital

Requisito aprovado pelo proprietário em 2026-12-09. Planejamento, não implementação. Preservar etapas 01–11 e controles existentes. Objetivo: crescimento líquido sustentável ajustado ao risco, sem promessa de rentabilidade ou meta compulsória de operações. Antes de implementar, inventariar e reutilizar módulos de pesquisa, memória, rentabilidade, risco e regimes existentes (MVP 1.6.x e etapa 08), evitando duplicidade.

## Entregas obrigatórias (pendentes)

- [ ] 12.01 RAC Capital Growth Engine: consolidar capital disponível e liquidado, oportunidades, custos e risco; decisões auditáveis e possibilidade de não operar.
- [ ] 12.02 Reinvestimento opt-in de lucros líquidos realizados e proventos, reserva configurável, juros compostos e simulações com cenários negativos; sem aumento automático de limites.
- [ ] 12.03 Alocação dinâmica por estratégia, agente, classe e conta, respeitando orçamento, liquidez, exposição, incerteza e veto independente de risco.
- [ ] 12.04 RAC Research Lab: pesquisa contínua, hipóteses, experimentos isolados, dados versionados, backtesting e registro de resultados negativos; sem execução arbitrária de código.
- [ ] 12.05 Aprendizado contínuo com memória individual/coletiva, proveniência, revisão, detecção de drift e versões reproduzíveis; aprendizado não autoriza produção.
- [ ] 12.06 Ranking champion/challenger por retorno líquido ajustado ao risco, Sharpe, Sortino, drawdown, amostra, estabilidade e custos; evitar seleção por lucro bruto ou amostra insuficiente.
- [ ] 12.07 Identificação de regimes de alta, baixa, lateralização, volatilidade e liquidez; avaliar incerteza e abstenção, sem presumir previsibilidade.
- [ ] 12.08 Inteligência macroeconômica: juros, inflação, câmbio, eventos e notícias com fontes verificáveis, horários e dados disponíveis no momento da decisão.
- [ ] 12.09 Previsões probabilísticas calibradas, intervalos, validação fora da amostra e comparação com baselines; bloquear uso de modelos degradados.
- [ ] 12.10 Monte Carlo e bootstrap apropriado à dependência temporal, cenários adversos, risco de ruína e sensibilidade a premissas; não tratar estimativas como garantias.
- [ ] 12.11 Otimização de carteiras com concentração, correlação variável, liquidez, custos, restrições e robustez; integrar etapa 11.
- [ ] 12.12 Proteção patrimonial: reserva, limites de perdas/drawdown, redução de exposição e circuit breakers; nunca remover travas automaticamente.
- [ ] 12.13 Recuperação de desempenho: diagnóstico de perdas, suspensão, retreinamento e revalidação; proibir martingale, aumento de risco para recuperar perdas e perseguição de metas.
- [ ] 12.14 Auditoria independente de dados, decisões, agentes, modelos, ordens e resultados; segregação de funções, histórico imutável conforme controles existentes e veto de risco.
- [ ] 12.15 Controle de custos de corretagem, spread, slippage, tributos aplicáveis, dados, infraestrutura e modelos; medir benefício líquido incremental.
- [ ] 12.16 Evolução controlada: registro de versões, aprovação, champion/challenger em PAPER, promoção gradual, rollback e monitoramento; nenhuma automodificação de código ou segurança em produção.
- [ ] 12.17 Dashboard Web: patrimônio, aportes, retiradas, resultado líquido, benchmark, drawdown, alocação, custos, ranking, experimentos, alertas e parâmetros autorizados; separar simulação e real.
- [ ] 12.18 Testes de estresse: crises, gaps, correlações extremas, baixa liquidez, falhas de dados/corretoras, preenchimento parcial, custos elevados e perdas prolongadas.
- [ ] 12.19 Homologação integrada: walk-forward, dados point-in-time, vieses de antecipação/sobrevivência, múltiplos testes, validação prospectiva PAPER, concorrência, reconciliação, backup, recuperação e regressão.
- [ ] 12.20 Ativação progressiva por estratégia e conta somente após critérios objetivos previamente definidos, revisão independente e autorização humana separada; monitoramento e reversão segura.

## Organização e critérios de aceite

Integrar etapa 08.16 para criação dinâmica, conforme demanda e orçamento, de lideranças e especialistas em pesquisa quantitativa, IA, gestão de capital, macroeconomia, preservação patrimonial, rentabilidade e auditoria. Não impor departamentos fixos. Ana coordena, Rebeca revisa evidências e Carlos mantém veto independente de risco. Nenhum agente pode elevar privilégios ou autorizar capital adicional.

Dependências: etapas 08.16, 09, 10 e 11 conforme classe e ambiente; desenvolvimento isolado permitido sem pular homologação. Definir critérios de promoção e suspensão antes dos testes, comparar benchmarks após custos, registrar incerteza e resultados negativos. Demonstrar que estratégias sem vantagem verificável ficam desabilitadas. Sem margem, alavancagem, saques ou transferências automáticas neste escopo. Nenhuma ordem REAL ou TESTNET autorizada por este registro. Todas as 20 entregas permanecem pendentes.
