# 11.05 - Indicadores de FII em exemplos declarados e ficticios

Base 15f6146, 28/12/2026. O requisito inclui departamento de FIIs, DY, P/VP, vacancia, contratos, qualidade de imoveis, credito, endividamento, liquidez e sustentabilidade de rendimentos. RacFiiIndicatorIllustration acrescenta aritmetica consultiva pura, sem duplicar RacDistributionTimeline, RacPatrimonialCashFlowAudit ou o catalogo de instrumentos. Entradas sinteticas SYNTH_ na mesma base monetaria BRL, com areas na mesma unidade declarada; sem uso de precos ou dados reais.

- DY ilustrativo: distribuicoes dos ultimos 12 meses / capitalizacao positiva; P/VP: capitalizacao / patrimonio positivo.
- Vacancia fisica: area vaga / area total. Divida bruta / ativos totais; recebimentos / aluguel contratado, ambos no mesmo periodo declarado; nao limitar artificialmente valores acima de 100%, por exemplo, recebimentos de atrasados.
- Liquidez: valor medio diario negociado declarado, sem estimar capacidade de execucao.
- Cobertura de distribuicoes: resultado recorrente distribuivel declarado / distribuicoes dos ultimos 12 meses, preservando resultado negativo, sem inferir sustentabilidade futura.

Denominador ausente, negativo ou menor que 0,01 nao gera razao. Dados inexistentes permanecem nulos; zeros validos sao preservados. Valores limitados a 10^15; area vaga superior a total e entradas negativas em campos nao negativos sao rejeitadas. SourceVerified, TradingAuthorized e RankingAuthorized sempre false. Nenhuma analise de qualidade de imovel, contrato individual, risco de credito, fonte, comparabilidade, preco justo, recomendacao, ranking ou negociacao.

Evidencia de TDD: RED PID18748, exit 1, CS0234/CS0246 por ausencia do tipo. GREEN PID31032, Release serial no-restore, exit 0, 61/61 aprovados (6 novos e 55 regressoes de indicadores, fatores, painel, catalogo, proventos e fluxo patrimonial), 0 falhas/ignorados. Cinco warnings preexistentes em outros arquivos; nenhum novo no incremento. Build de projetos referenciados completo. Suite integral e integracao viva nao executadas. Sem DB, migration, rede, API operacional ou ordem.

Estado 11.05: incremento tecnico parcial aprovado no escopo sintetico. Falta departamento/consumidor integrado de pesquisa, dados temporais completos e qualidade de imoveis, contratos e credito com criterios verificaveis, metodologia de sustentabilidade e validacao integrada PAPER. Aceite em producao continua em trilha separada. Nao declarar 100%.
