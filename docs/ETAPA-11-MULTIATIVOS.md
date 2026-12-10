# Etapa 11 — Plataforma multiativos e gestão patrimonial

Requisito aprovado pelo proprietário em 2026-12-09. Planejamento, não implementação. Preservar etapas 01–10, organização dinâmica, integração Binance Spot e todas as travas. Escopo inicial: criptomoedas, ações e FIIs brasileiros; renda fixa e mercados internacionais são expansões futuras sujeitas a aprovação.

## Entregas obrigatórias (pendentes)

- [ ] 11.01 Arquitetura multiativos: cadastro de instrumentos, classes, mercados, moedas, calendários, precisão, lotes e regras de liquidação; migração incremental sem perda de histórico.
- [ ] 11.02 Integração B3 por dados e APIs oficiais/licenciados; validar disponibilidade, termos, custos, direitos de dados e negociação automatizada por provedor.
- [ ] 11.03 Cadastro Web de corretoras tradicionais e contas, reutilizando adaptadores, cofre de segredos e controles da etapa 10; não presumir API de negociação disponível.
- [ ] 11.04 Departamento de ações: estratégias homologadas de longo prazo, dividendos e negociação; indicadores P/L, P/VP, ROE, ROIC, dívida e fluxo de caixa.
- [ ] 11.05 Departamento de FIIs: DY, P/VP, vacância, contratos, qualidade de imóveis, crédito, endividamento, liquidez e sustentabilidade de rendimentos.
- [ ] 11.06 Integrar contratação dinâmica de líderes, especialistas e agentes por classe, mercado, competência e demanda; orçamento, homologação e veto independente de risco.
- [ ] 11.07 Análise fundamentalista automatizada com fontes verificáveis, datas, revisão de evidências e dados disponíveis no momento da decisão.
- [ ] 11.08 Análise técnica, regimes, liquidez e estratégias independentes por classe; respeitar sessões, leilões, feriados e interrupções.
- [ ] 11.09 Gestão de dividendos, JCP e rendimentos de FIIs: datas, direitos, recebimentos, conciliação e histórico; não presumir rendimentos garantidos.
- [ ] 11.10 Reinvestimento automático opt-in, somente sobre saldo liquidado e disponível, dentro dos limites e autorizações definidos pelo proprietário.
- [ ] 11.11 Carteira patrimonial consolidada por conta, ativo, classe e moeda; custos, proventos, posições, resultado líquido realizado/não realizado e reconciliação sem dupla contagem.
- [ ] 11.12 Alocação e rebalanceamento configuráveis pela Web, limites por classe, reserva, tolerâncias, custos e impostos; não aumentar capital automaticamente.
- [ ] 11.13 Eventos corporativos (desdobramentos, grupamentos, subscrições etc.), custo médio e relatórios tributários conforme regras vigentes verificadas; revisão humana, sem presumir apuração fiscal definitiva.
- [ ] 11.14 Risco multiativos global e por conta/classe: concentração, correlação, drawdown, liquidez, exposição, liquidação e parada de emergência; sem margem, alavancagem ou venda descoberta no escopo inicial.
- [ ] 11.15 Dashboard Web: patrimônio, alocação, rentabilidade líquida, proventos, riscos, ordens, corretoras, equipes e configurações por classe; separar PAPER/TESTNET/REAL.
- [ ] 11.16 Backtesting e PAPER com custos, eventos corporativos, dados point-in-time, vieses de sobrevivência e antecipação, validação fora da amostra e prospectiva; resultados negativos registrados.
- [ ] 11.17 Homologação individual de adaptadores e contas: dados, ordens, cancelamento, preenchimento parcial, idempotência, reconciliação, falhas, concorrência, segurança e recuperação; comparar execução/custos na B3, sem pressupor preços independentes por corretora.
- [ ] 11.18 Ativação controlada por classe e conta após testes, regressão, aprovação humana e autorização financeira separada; monitoramento, limites e reversão segura.

## Critérios de aceite e dependências

Concluir dependências das etapas 08.16 (organização dinâmica), 09 (ativação controlada) e 10 (multicorretoras/SOR). Desenvolvimento isolado pode ocorrer em paralelo sem pular homologação. Demonstrar cadastro Web, carteira consolidada, contratação dinâmica, simulação de ações/FIIs, eventos corporativos, proventos, rebalanceamento, isolamento de contas e veto de risco. APIs e corretoras tradicionais são candidatas até verificação e homologação. Nenhuma autorização de ordens reais, transferências, saques ou contratação de serviços pagos é concedida por este documento. Rentabilidade não garantida. Todas as entregas permanecem pendentes.


## Ampliação aprovada em 2026-12-09 — seleção e substituição inteligente de ativos

RAC Smart Portfolio Engine: complementar 11.01–11.18 e etapa 12, reutilizando componentes existentes. Buscar vantagem líquida esperada ajustada ao risco, sem garantia de retorno.

- [ ] 11.19 Expandir universo B3 para ETFs, BDRs, FIAGROs, FI-INFRA e outras classes homologadas individualmente; renda fixa e mercados internacionais diretos permanecem sujeitos a aprovação.
- [ ] 11.20 Rastrear oportunidades elegíveis com dados licenciados, atualizados e verificáveis.
- [ ] 11.21 Ranking por classe, objetivo, fundamentos, preço, liquidez, risco e confiança; não decidir apenas por pontuação.
- [ ] 11.22 Estimar preço justo por metodologias adequadas à classe, com intervalos e sensibilidade.
- [ ] 11.23 Detectar deterioração de fundamentos, governança, crédito e tese; queda de preço isolada não implica venda.
- [ ] 11.24 Comparar posições atuais com alternativas, inclusive manter e reserva, considerando retorno total esperado e risco.
- [ ] 11.25 Substituir total ou parcialmente ativos somente quando vantagem líquida esperada superar margem configurada e risco aprovar; respeitar saldo liquidado, execução parcial e reconciliação.
- [ ] 11.26 Considerar impostos vigentes, taxas, spread, slippage e custo de oportunidade; relatórios sujeitos a revisão.
- [ ] 11.27 Rebalancear dentro de limites autorizados, tolerâncias, diversificação, frequência e teto de rotatividade.
- [ ] 11.28 Monitorar proventos anunciados e estimados, distinguindo fatos de projeções e avaliando sustentabilidade.
- [ ] 11.29 Identificar ativos potencialmente subavaliados, incluindo risco de armadilhas de valor.
- [ ] 11.30 Revisar teses periodicamente e por eventos, registrando evidências, incerteza e motivos de compra, aumento, manutenção, redução, substituição ou venda.
- [ ] 11.31 Dashboard de oportunidades, comparações, decisões, custos, justificativas e parâmetros Web.
- [ ] 11.32 Aprender com decisões positivas e negativas, comparar benchmarks e contrafactuais, controlar vieses e versões; sem autopromoção de modelos.
- [ ] 11.33 Homologar gestão autônoma em PAPER com dados point-in-time, eventos corporativos, impostos, liquidação, falhas, rotatividade, validação prospectiva e veto independente de risco.

## Ampliação aprovada — instituições financeiras e múltiplas carteiras Web

- [ ] 11.34 Cadastro dinâmico de instituições e contas por adaptadores homologados: Rico, XP, Nubank, BTG, Clear, Inter e outras candidatas; validar APIs, termos e capacidades, sem presumir execução disponível.
- [ ] 11.35 Criar, editar, arquivar e listar múltiplas carteiras persistentes, com identificadores e histórico.
- [ ] 11.36 Vincular carteira a conta/instituição e ambiente; permitir várias carteiras lógicas por conta somente com segregação contábil, reservas e prevenção de dupla alocação.
- [ ] 11.37 Configurar classes e ativos permitidos por carteira, conforme capacidade homologada da instituição.
- [ ] 11.38 Configurar objetivos (renda, crescimento, equilibrado, negociação), estratégias, horizonte, revisão e autonomia.
- [ ] 11.39 Limites individuais de capital, concentração, setor, perdas, risco, reserva e rotatividade; limites globais prevalecem.
- [ ] 11.40 Sincronizar saldos, posições, ordens, proventos e liquidação; bloquear execução com dados inconsistentes ou vencidos.
- [ ] 11.41 Gestão individual em modos manual assistido, somente leitura ou automático autorizado; sem contornar restrições de API.
- [ ] 11.42 Reinvestimento opt-in por carteira, somente saldo disponível e limites autorizados.
- [ ] 11.43 Habilitar substituição inteligente individualmente, com margem mínima de vantagem, custos, aprovação manual ou autorização prévia e veto de risco.
- [ ] 11.44 Consolidar patrimônio e desempenho líquido entre instituições, contas e carteiras sem dupla contagem, separando ambientes.
- [ ] 11.45 Importar extratos e posições por formatos autorizados, validar origem, duplicidade, datas e conciliação; dados importados não autorizam ordens.
- [ ] 11.46 Integrar contratação dinâmica de agentes e líderes por carteira, competência e demanda, com orçamento e homologação; sem concessão de privilégios financeiros.
- [ ] 11.47 Dashboard administrativo Web com cadastro de instituições, carteiras, objetivos, classes, capital, modos, saldos, riscos, oportunidades, histórico e parada individual/global.
- [ ] 11.48 Homologar cadastro, cofre de segredos, permissões, isolamento, importação, reconciliação, execução simulada, concorrência, recuperação e regressão integrada.

Critérios obrigatórios: demonstrar configuração Web sem editar código para provedores suportados; múltiplas carteiras independentes; comparação e substituição líquida justificável; ausência de operação quando nenhuma alternativa compensa; modalidades somente leitura e manual para instituições sem API de ordens. Credenciais nunca expostas ao navegador após cadastro, logs ou Git; sem scraping de login ou contorno de MFA. Não habilitar saques, transferências, margem, alavancagem ou venda descoberta. Nenhuma ordem REAL/TESTNET autorizada por este registro. Ativação 11.18 depende da homologação das extensões aplicáveis. Todas as 30 entregas são planejamento pendente.
